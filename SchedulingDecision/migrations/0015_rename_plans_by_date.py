import re

from django.db import migrations
from django.utils import timezone


LEGACY_PLAN_NO = re.compile(r"^PP-\d{8}-[0-9A-Fa-f]{8}$")
NUMBERED_PLAN_NO = re.compile(r"^计划-(\d{8})-(\d+)$")


def rename_plan_numbers(apps, schema_editor):
    ProductionPlan = apps.get_model("SchedulingDecision", "ProductionPlan")
    existing = set(ProductionPlan.objects.values_list("plan_no", flat=True))
    used_by_day = {}
    for value in existing:
        matched = NUMBERED_PLAN_NO.fullmatch(value)
        if not matched:
            continue
        day, sequence = matched.groups()
        used_by_day[day] = max(used_by_day.get(day, 0), int(sequence))

    legacy_rows = ProductionPlan.objects.filter(plan_no__startswith="PP-").order_by("created_at", "id")
    for plan in legacy_rows.iterator():
        if not LEGACY_PLAN_NO.fullmatch(plan.plan_no):
            continue
        day = timezone.localtime(plan.created_at).strftime("%Y%m%d")
        sequence = used_by_day.get(day, 0) + 1
        candidate = f"计划-{day}-{sequence:02d}"
        while candidate in existing:
            sequence += 1
            candidate = f"计划-{day}-{sequence:02d}"
        existing.discard(plan.plan_no)
        existing.add(candidate)
        used_by_day[day] = sequence
        ProductionPlan.objects.filter(pk=plan.pk).update(plan_no=candidate)


class Migration(migrations.Migration):

    dependencies = [
        ("SchedulingDecision", "0014_rename_stations_by_function"),
    ]

    operations = [
        migrations.RunPython(rename_plan_numbers, migrations.RunPython.noop),
    ]
