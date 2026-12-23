from django.db import migrations


STATION_RENAMES = {
    "S1": ("工作站 S1", "S1放货点"),
    "S2": ("工作站 S2", "S2机床"),
    "S3": ("工作站 S3", "S3取货点"),
    "S4": ("工作站 S4", "S4机床"),
    "S5": ("工作站 S5", "S5取货点"),
    "S6": ("工作站 S6", "S6机床"),
    "S7": ("工作站 S7", "S7机床"),
    "S8": ("工作站 S8", "S8放货点"),
    "S9": ("工作站 S9", "S9放货点"),
    "S10": ("工作站 S10", "S10刀具库"),
}


def rename_stations(apps, schema_editor):
    MapNode = apps.get_model("SchedulingDecision", "MapNode")
    for code, (legacy_name, functional_name) in STATION_RENAMES.items():
        MapNode.objects.filter(code=code, name=legacy_name).update(name=functional_name)


def restore_legacy_names(apps, schema_editor):
    MapNode = apps.get_model("SchedulingDecision", "MapNode")
    for code, (legacy_name, functional_name) in STATION_RENAMES.items():
        MapNode.objects.filter(code=code, name=functional_name).update(name=legacy_name)


class Migration(migrations.Migration):

    dependencies = [
        ("SchedulingDecision", "0013_merge_20261130_1049"),
    ]

    operations = [
        migrations.RunPython(rename_stations, restore_legacy_names),
    ]
