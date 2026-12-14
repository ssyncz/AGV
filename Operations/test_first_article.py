from tempfile import TemporaryDirectory
from uuid import uuid4

from django.test import TestCase
from rest_framework.test import APIClient

from .models import OperationStep, WorkOrder


class FirstArticleReleaseTests(TestCase):
    def setUp(self):
        media = TemporaryDirectory()
        self.addCleanup(media.cleanup)
        settings = self.settings(MEDIA_ROOT=media.name)
        settings.enable()
        self.addCleanup(settings.disable)
        self.client = APIClient()
        order = WorkOrder.objects.create(title="首件检验回归", status=WorkOrder.Status.IN_PROGRESS)
        self.step = OperationStep.objects.create(
            work_order=order, code="OP-020", name="生产加工", sequence_number=20,
            step_type=OperationStep.StepType.PRODUCTION, status=OperationStep.Status.IN_PROGRESS,
        )
        self.step_url = f"/api/v1/operations/operation-steps/{self.step.pk}/"
        self.url = self.step_url + "first-article/"

    def test_confirm_fail_retest_and_release(self):
        response = self.client.post(self.url, {"demo": True}, format="json")
        self.assertEqual(response.status_code, 200, response.data)
        plan = response.data["plan"]
        dimension = next(item for item in plan["candidates"] if item["text"].startswith("Ø"))
        self.assertEqual(dimension["dimension"]["upper"], "20.05")
        preview = self.client.get(self.url + "preview/")
        self.addCleanup(preview.close)
        self.assertEqual(preview["Content-Type"], "image/png")
        self.assertEqual(self.client.post(self.step_url + "complete/").status_code, 400)

        response = self.client.post(self.url + "confirm/", {
            "version": plan["version"],
            "dimensions": [dict(dimension["dimension"], candidate_id=dimension["id"])],
        }, format="json")
        self.assertEqual(response.status_code, 200, response.data)
        version = response.data["plan"]["version"]
        invalid = self.client.post(self.url + "measure/", {
            "version": version, "request_id": str(uuid4()), "measurements": [{"id": 2, "measured": "20.07"}],
        }, format="json")
        self.assertEqual(invalid.status_code, 400)

        submission = {
            "version": version, "request_id": str(uuid4()), "measurements": [{"id": 1, "measured": "20.07"}],
        }
        failed = self.client.post(self.url + "measure/", submission, format="json")
        self.assertEqual(failed.status_code, 200, failed.data)
        self.assertEqual(failed.data["plan"]["status"], "fail")
        self.assertEqual(failed.data["plan"]["attempts"][0]["results"][0]["deviation"], "0.020000")
        retry = self.client.post(self.url + "measure/", submission, format="json")
        self.assertEqual(len(retry.data["plan"]["attempts"]), 1)
        self.assertEqual(self.client.post(self.step_url + "complete/").status_code, 400)

        submission.update(request_id=str(uuid4()), measurements=[{"id": 1, "measured": "20.05"}])
        passed = self.client.post(self.url + "measure/", submission, format="json")
        self.assertEqual(passed.status_code, 200, passed.data)
        self.assertEqual(passed.data["plan"]["status"], "pass")
        self.assertEqual(len(passed.data["plan"]["attempts"]), 2)
        self.assertEqual(self.client.post(self.step_url + "complete/").status_code, 200)
