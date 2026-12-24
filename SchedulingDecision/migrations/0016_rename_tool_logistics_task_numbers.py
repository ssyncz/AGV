import re

from django.db import migrations
from django.utils import timezone


LEGACY_TOOL_TASK_NO = re.compile(r"^(TC-|RT-)")
NUMBERED_TOOL_TASK_NO = re.compile(r"^刀具物流-(\d{8})-(\d+)$")


def rename_tool_logistics_numbers(apps, schema_editor):
    TransportTask = apps.get_model("SchedulingDecision", "TransportTask")
    existing = set(TransportTask.objects.values_list("task_no", flat=True))
    used_by_day = {}
    for value in existing:
        matched = NUMBERED_TOOL_TASK_NO.fullmatch(value)
        if not matched:
            continue
        day, sequence = matched.groups()
        used_by_day[day] = max(used_by_day.get(day, 0), int(sequence))

    task_rows = TransportTask.objects.filter(
        biz_type__in=["tool_change", "tool_return"],
    ).order_by("created_at", "id")
    for task in task_rows.iterator():
        if not LEGACY_TOOL_TASK_NO.match(task.task_no):
            continue
        day = timezone.localtime(task.created_at).strftime("%Y%m%d")
        sequence = used_by_day.get(day, 0) + 1
        candidate = f"刀具物流-{day}-{sequence:02d}"
        while candidate in existing:
            sequence += 1
            candidate = f"刀具物流-{day}-{sequence:02d}"
        existing.discard(task.task_no)
        existing.add(candidate)
        used_by_day[day] = sequence
        TransportTask.objects.filter(pk=task.pk).update(task_no=candidate)


class Migration(migrations.Migration):

    dependencies = [
        ("SchedulingDecision", "0015_rename_plans_by_date"),
    ]

    operations = [
        migrations.RunPython(rename_tool_logistics_numbers, migrations.RunPython.noop),
    ]
