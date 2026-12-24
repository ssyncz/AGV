import re

from django.db import migrations
from django.utils import timezone


LEGACY_WORK_ORDER_NO = re.compile(r"^WO-\d{8}-[0-9A-Fa-f]{6}$")
NUMBERED_WORK_ORDER_NO = re.compile(r"^工单-(\d{8})-(\d+)$")


def rename_work_order_numbers(apps, schema_editor):
    WorkOrder = apps.get_model("Operations", "WorkOrder")
    existing = set(WorkOrder.objects.values_list("order_no", flat=True))
    used_by_day = {}
    for value in existing:
        matched = NUMBERED_WORK_ORDER_NO.fullmatch(value)
        if not matched:
            continue
        day, sequence = matched.groups()
        used_by_day[day] = max(used_by_day.get(day, 0), int(sequence))

    legacy_rows = WorkOrder.objects.filter(order_no__startswith="WO-").order_by("created_at", "id")
    for work_order in legacy_rows.iterator():
        if not LEGACY_WORK_ORDER_NO.fullmatch(work_order.order_no):
            continue
        day = timezone.localtime(work_order.created_at).strftime("%Y%m%d")
        sequence = used_by_day.get(day, 0) + 1
        candidate = f"工单-{day}-{sequence:02d}"
        while candidate in existing:
            sequence += 1
            candidate = f"工单-{day}-{sequence:02d}"
        existing.discard(work_order.order_no)
        existing.add(candidate)
        used_by_day[day] = sequence
        WorkOrder.objects.filter(pk=work_order.pk).update(order_no=candidate)


class Migration(migrations.Migration):

    dependencies = [
        ("Operations", "0004_firstarticleplan_firstarticleattempt"),
    ]

    operations = [
        migrations.RunPython(rename_work_order_numbers, migrations.RunPython.noop),
    ]
