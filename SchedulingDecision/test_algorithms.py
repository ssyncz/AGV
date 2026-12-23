from __future__ import annotations

from datetime import datetime, timedelta
from types import SimpleNamespace
from unittest import mock

from django.test import SimpleTestCase

from .models import TransportTask

from .services import (
    GraphRouter,
    ReservationTable,
    _edge_key,
    _plan_task_route,
    build_regret_insertion_solution,
    improve_solution_alns,
)


class TravelTimeRoutingTests(SimpleTestCase):
    """路径规划：速度受限时按真实行驶时间选路，而不是只看距离。"""

    GRAPH = {
        1: [(2, 10.0, 0.5), (3, 6.0, 2.0)],
        3: [(2, 6.0, 2.0)],
        2: [],
    }

    def test_router_prefers_faster_path_when_speed_is_given(self):
        router = GraphRouter(self.GRAPH)

        distance_path = router.path(1, 2)
        time_path = router.path(1, 2, speed=2.0)

        self.assertEqual(distance_path.nodes, [1, 2])
        self.assertEqual(distance_path.distance, 10.0)
        self.assertEqual(time_path.nodes, [1, 3, 2])
        self.assertEqual(time_path.distance, 12.0)
        self.assertAlmostEqual(time_path.duration, 6.0, places=3)

    def test_k_shortest_paths_returns_ordered_alternatives(self):
        router = GraphRouter(self.GRAPH)

        paths = router.k_shortest_paths(1, 2, k=2, speed=2.0)

        self.assertEqual([path.nodes for path in paths], [[1, 3, 2], [1, 2]])
        self.assertLess(paths[0].duration, paths[1].duration)

    def test_cache_is_separated_by_speed_mode(self):
        router = GraphRouter(self.GRAPH)

        self.assertEqual(router.path(1, 2).nodes, [1, 2])
        self.assertEqual(router.path(1, 2, speed=2.0).nodes, [1, 3, 2])


class EdgeConflictRoutingTests(SimpleTestCase):
    """节点 + 边预约：最短路被占用时应能绕行。"""

    GRAPH = {
        1: [(2, 4.0, 1.0), (3, 4.0, 1.0)],
        3: [(2, 4.0, 1.0)],
        2: [],
    }

    def setUp(self):
        self.router = GraphRouter(self.GRAPH)
        self.now = datetime(2026, 1, 1, 8, 0, 0)
        self.agv = SimpleNamespace(id=1, speed=1.0, current_node_id=1)
        self.task = SimpleNamespace(
            id=10, pickup_node_id=2, dropoff_node_id=2, biz_type=TransportTask.BizType.TOOL_CHANGE,
        )

    def test_blocked_edge_triggers_alternative_route(self):
        normal = _plan_task_route(
            self.agv,
            self.task,
            self.router,
            self.now,
            ReservationTable(),
            detail=True,
        )
        self.assertEqual(normal[0]["nodes"], [1, 2])

        blocked = ReservationTable()
        blocked.edges[_edge_key(1, 2)] = [
            {
                "start": self.now,
                "end": self.now + timedelta(seconds=10),
                "agv_id": 99,
                "task_id": 999,
            }
        ]
        route, finish, _, distance, wait_seconds = _plan_task_route(
            self.agv,
            self.task,
            self.router,
            self.now,
            blocked,
            detail=True,
        )

        self.assertEqual(route["nodes"], [1, 3, 2])
        self.assertEqual(distance, 8.0)
        self.assertEqual(wait_seconds, 0.0)
        self.assertLessEqual((finish - self.now).total_seconds(), 20.0)
        self.assertFalse(any(item["reason"] == "路段避碰等待" for item in route["waits"]))

    def test_timeline_departure_matches_finish_time(self):
        route, finish, _, _, _ = _plan_task_route(
            self.agv,
            self.task,
            self.router,
            self.now,
            ReservationTable(),
            detail=True,
        )
        self.assertAlmostEqual(
            route["timeline"][-1]["departure_seconds"],
            (finish - self.now).total_seconds(),
            places=2,
        )

    def test_reservation_clone_is_independent(self):
        original = ReservationTable()
        original.edges[(1, 2)] = [
            {"start": self.now, "end": self.now, "agv_id": 1, "task_id": 1}
        ]
        cloned = original.clone()
        cloned.edges[(1, 2)][0]["agv_id"] = 2
        self.assertEqual(original.edges[(1, 2)][0]["agv_id"], 1)
        self.assertNotIn(3, cloned.nodes)


class RegretAndAlnsTests(SimpleTestCase):
    """Regret 插入与 ALNS 的纯逻辑测试，不依赖数据库。"""

    TASK_IDS = [101, 102, 103, 104, 105, 106]

    def setUp(self):
        self.now = datetime(2026, 10, 19, 8, 0, 0)
        self.router = GraphRouter(
            {
                node: [
                    (other, float(abs(node - other) + 1), 1.0)
                    for other in range(1, 9)
                    if other != node
                ]
                for node in range(1, 9)
            }
        )
        self.tasks = [
            SimpleNamespace(
                id=task_id,
                task_no=f"T{task_id}",
                pickup_node_id=(task_id - 100) % 6 + 2,
                dropoff_node_id=(task_id - 100) % 6 + 3,
                cargo_weight=10.0,
                priority=2,
                release_at=None,
                due_at=None,
                created_at=None,
            )
            for task_id in self.TASK_IDS
        ]
        self.task_map = {task.id: task for task in self.tasks}
        self.agvs = [
            SimpleNamespace(
                id=agv_id,
                code=f"AGV{agv_id}",
                current_node_id=1,
                payload_capacity=100.0,
            )
            for agv_id in (1, 2, 3)
        ]

    def _fake_evaluate(
        self,
        tasks,
        agvs,
        orders,
        router,
        now,
        weights=None,
        allow_partial=False,
        detail=True,
        **kwargs,
    ):
        normalized = {int(key): list(value) for key, value in orders.items() if value}
        flattened = [task_id for order in normalized.values() for task_id in order]
        valid = (
            len(flattened) == len(set(flattened))
            and set(flattened).issubset(set(self.TASK_IDS))
        )
        complete = set(flattened) == set(self.TASK_IDS)
        feasible = valid and (allow_partial or complete)
        if not feasible:
            return SimpleNamespace(
                feasible=False, objective=float("inf"), orders=normalized
            )
        cost = 0.0
        agv_map = {agv.id: agv for agv in agvs}
        for agv_id, order in normalized.items():
            agv = agv_map[agv_id]
            cost += agv_id * 2.0
            previous_node = agv.current_node_id
            for task_id in order:
                task = self.task_map[task_id]
                cost += router.path(previous_node, task.pickup_node_id).distance
                cost += router.path(task.pickup_node_id, task.dropoff_node_id).distance
                previous_node = task.dropoff_node_id
        return SimpleNamespace(feasible=True, objective=cost, orders=normalized)

    def test_regret_insertion_assigns_every_task(self):
        with mock.patch(
            "SchedulingDecision.services.evaluate_solution", side_effect=self._fake_evaluate
        ):
            evaluation = build_regret_insertion_solution(
                self.tasks,
                self.agvs,
                self.router,
                self.now,
                time_budget=2.0,
            )

        self.assertTrue(evaluation.feasible)
        flattened = sorted(
            task_id for order in evaluation.orders.values() for task_id in order
        )
        self.assertEqual(flattened, sorted(self.TASK_IDS))

    def test_alns_is_deterministic_and_preserves_all_tasks(self):
        initial_orders = {1: [101, 102], 2: [103, 104], 3: [105, 106]}
        initial = self._fake_evaluate(
            self.task_map, self.agvs, initial_orders, self.router, self.now
        )

        with mock.patch(
            "SchedulingDecision.services.evaluate_solution", side_effect=self._fake_evaluate
        ):
            first, first_iterations = improve_solution_alns(
                initial,
                self.task_map,
                self.agvs,
                self.router,
                self.now,
                max_iterations=20,
                time_budget=3.0,
                seed=42,
            )
            second, _ = improve_solution_alns(
                initial,
                self.task_map,
                self.agvs,
                self.router,
                self.now,
                max_iterations=20,
                time_budget=3.0,
                seed=42,
            )

        self.assertTrue(first.feasible)
        self.assertGreater(first_iterations, 0)
        self.assertLessEqual(first.objective, initial.objective + 1e-9)
        self.assertEqual(first.orders, second.orders)
        flattened = sorted(
            task_id for order in first.orders.values() for task_id in order
        )
        self.assertEqual(flattened, sorted(self.TASK_IDS))
