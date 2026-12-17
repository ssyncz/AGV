using System;

namespace AgvTwin
{
    [Serializable]
    public class MapNodeDto
    {
        public int id;
        public string code;
        public string name;
        public string node_type;
        public string node_type_display;
        public float x;
        public float y;
        public bool is_active;
    }

    [Serializable]
    public class MapEdgeDto
    {
        public int id;
        public int start_node;
        public int end_node;
        public MapNodeDto start_node_detail;
        public MapNodeDto end_node_detail;
        public float distance;
        public float speed_limit;
        public bool bidirectional;
        public bool is_active;
    }

    [Serializable]
    public class MapObstacleDto
    {
        public int id;
        public string code;
        public string name;
        public float x;
        public float y;
        public float width;
        public float height;
        public bool is_active;
    }

    [Serializable]
    public class AgvDto
    {
        public int id;
        public string code;
        public string name;
        public string model_name;
        public string status;
        public string status_display;
        public int current_node;
        public MapNodeDto current_node_detail;
        public float battery_percent;
        public float payload_capacity;
        public float speed;
        public int active_task_count;
    }

    [Serializable]
    public class RouteDataDto
    {
        public int[] nodes;
        public int? start_node;
        public int? pickup_node;
        public int? dropoff_node;
    }

    [Serializable]
    public class ActiveRouteDto
    {
        public int task_id;
        public string task_no;
        public int? work_order_id;
        public string work_order_no;
        public int? production_plan_id;
        public string production_plan_no;
        public int? agv_id;
        public string agv_code;
        public string status;
        public int priority;
        public int sequence_number;
        public int dispatch_order;
        public int? schedule_run_id;
        public RouteDataDto route;
        public int pickup_node;
        public int dropoff_node;
        public float total_distance;
        public float estimated_duration;
        public string scheduled_start;
        public string scheduled_end;
    }

    [Serializable]
    public class MapPayloadDto
    {
        public MapNodeDto[] nodes;
        public MapEdgeDto[] edges;
        public MapObstacleDto[] obstacles;
        public AgvDto[] agvs;
        public ActiveRouteDto[] active_routes;
    }
}