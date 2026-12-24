from django.db import migrations


def sync_tool_change_task_numbers(apps, schema_editor):
    ToolChangeRecord = apps.get_model("EquipmentMonitoring", "ToolChangeRecord")
    TransportTask = apps.get_model("SchedulingDecision", "TransportTask")

    for record in ToolChangeRecord.objects.all().iterator():
        updates = []
        if record.change_task_id:
            number = TransportTask.objects.filter(pk=record.change_task_id).values_list("task_no", flat=True).first()
            if number and number != record.change_task_no:
                record.change_task_no = number
                updates.append("change_task_no")
        if record.return_task_id:
            number = TransportTask.objects.filter(pk=record.return_task_id).values_list("task_no", flat=True).first()
            if number and number != record.return_task_no:
                record.return_task_no = number
                updates.append("return_task_no")
        if updates:
            record.save(update_fields=updates)


class Migration(migrations.Migration):

    dependencies = [
        ("EquipmentMonitoring", "0006_toolchangerecord_change_task_and_more"),
        ("SchedulingDecision", "0016_rename_tool_logistics_task_numbers"),
    ]

    operations = [
        migrations.RunPython(sync_tool_change_task_numbers, migrations.RunPython.noop),
    ]
