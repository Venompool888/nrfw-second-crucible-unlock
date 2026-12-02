"""Validate T-038/T-040 restored-enemy bindings and 7-room dual-enemy alignment (offline, no hashes)."""
import copy
import json
from pathlib import Path

TASK = Path(__file__).resolve().parents[2]
FACTION_RISEN_AFFIX = 1088964236333637769
FIRE_INFUSION_AFFIX = 1369230947554964141
PRISONNER_BRUTE_BOSS_AFFIX = 4414630792612860875
INQUISITOR_VIEW = 1179561040136451724
KEEPER_VIEW_BLACK = 3921529471912811674
KEEPER_BOSS_VIEW = 245547919822075436
KEEPER_GS_BOSS_VIEW = 383052750050437675
RISEN_GREATAXE_VIEW = 2296993486721618178
DUELIST_VIEW = 2068748903748226794
CAVE_HAMMER_VIEW = 2052555454811022408
BRUTE_FEMALE_VIEW = 722855385675698443
# T-077: staff actions whose SpawnEntityEvents point at entity prototypes stripped from the
# public build (1517195206467649175 / 1216095536748647184 / 3691129084533141998).
STAFF_MISSING_SPAWN_ACTIONS = [
    3356984145834573191,  # enemyStaffMagicProjectileData
    1551878732143769872,  # enemyStaffMagicBoomData
    276077059702575896,   # enemyStaffBackstabProtectionData
    1980494871944493826,  # enemyStaffMagicMultipleProjectilesData (unlock)
    231513580776679527,   # enemyStaffMagicAOEData (unlock)
]

EXPECTED_ROOMS = [
    ("inquisitor_halberd", "inquisitor_double_daggers"),
    ("inquisitor_greatsword", "inquisitor_staff"),
    ("inquisitor_bruiser", "keeper_sword_shield_left"),
    ("keeper_greatsword", "duelist_rapier"),
    ("dead_tide_curved_sword", "dead_tide_crossbow"),
    ("dead_tide_great_curved_sword", "cave_greathammer"),
    ("dead_tide_bruiser", "brute_female"),
]


def has_private_weapon(profile):
    return bool(profile.get("blocked_actions")) or (profile.get("parried_hit_reaction_guid", 0) > 0) or (profile.get("recoil_reaction_guid", 0) > 0)


def validate(bindings, rooms):
    if bindings.get("schema_version") != 1 or bindings.get("steam_build_id") != "22928553":
        raise ValueError("Unexpected schema_version or steam_build_id")
    profiles = bindings.get("profiles") or []
    stages = rooms.get("stages") or []
    if len(profiles) != 14 or len(stages) != 7:
        raise ValueError("Expected exact 14 restored profiles and 7 dual-enemy stages")

    by_key = {p["key"]: p for p in profiles}
    if len(by_key) != 14:
        raise ValueError("Duplicate profile key")
    if "keeper_sword_shield_right" in by_key:
        raise ValueError("Deprecated duplicate keeper_sword_shield_right still present")

    stage_pairs = [(s["profile_key"], s["secondary_profile_key"]) for s in stages]
    if stage_pairs != EXPECTED_ROOMS:
        raise ValueError(f"Rooms stage pairing mismatch: {stage_pairs}")

    stage_flat = [k for pair in stage_pairs for k in pair]
    if len(set(stage_flat)) != 14 or set(stage_flat) != set(by_key):
        raise ValueError("Stage profile set diverges from bindings profiles")

    if bindings.get("source_qdb_sha256") != rooms.get("source_qdb_sha256"):
        raise ValueError("Bindings and rooms QDB identifiers differ")

    total_spawners = sum(len(s.get("spawner_guids") or []) for s in stages)
    if total_spawners != 81:
        raise ValueError(f"Expected 81 total spawners across 7 arenas, got {total_spawners}")

    for s in stages:
        p1, p2 = by_key[s["profile_key"]], by_key[s["secondary_profile_key"]]
        if p1["enemy_faction"] != p2["enemy_faction"]:
            raise ValueError(f"Faction mismatch within room ({s['profile_key']}, {s['secondary_profile_key']})")

    for p in profiles:
        affixes = p.get("additional_affixes") or []
        if FACTION_RISEN_AFFIX in affixes:
            raise ValueError(f"Forbidden FactionRisen affix in {p['key']}")
        if PRISONNER_BRUTE_BOSS_AFFIX in affixes:
            raise ValueError(f"Forbidden PrisonnerBruteBoss affix in {p['key']}")

    if profiles[0]["key"] != "inquisitor_halberd" or profiles[0].get("costume_source_view_guid") != INQUISITOR_VIEW:
        raise ValueError("Halberd costume mismatch")
    if profiles[0].get("parried_hit_reaction_guid") != 2167118018878239289 or profiles[0].get("recoil_reaction_guid") != 2092594356886952694:
        raise ValueError("Halberd reaction bindings missing")

    if profiles[1]["key"] != "inquisitor_greatsword" or profiles[1].get("costume_source_view_guid") != KEEPER_VIEW_BLACK:
        raise ValueError("inquisitor_greatsword costume mismatch")

    if profiles[3]["key"] != "keeper_greatsword" or profiles[3]["view_template_guid"] != KEEPER_GS_BOSS_VIEW or profiles[3]["enemy_faction"] != 32768:
        raise ValueError("keeper_greatsword official view/faction mismatch")
    if profiles[4]["key"] != "keeper_sword_shield_left" or profiles[4]["view_template_guid"] != KEEPER_BOSS_VIEW or profiles[4]["enemy_faction"] != 32768:
        raise ValueError("keeper_sword_shield_left official view/faction mismatch")

    r6 = profiles[5]
    if r6["key"] != "inquisitor_double_daggers" or r6["npc_template_guid"] != 1566415545170177120 or r6["weapon_guid"] != 1552071003108639402:
        raise ValueError("Profile 5 must be inquisitor_double_daggers")
    if r6.get("costume_source_view_guid") != INQUISITOR_VIEW or r6.get("parried_hit_reaction_guid") != 2122162585542657617 or r6.get("recoil_reaction_guid") != 1496781608746759672:
        raise ValueError("double daggers costume/reaction mismatch")

    if profiles[6]["key"] != "dead_tide_curved_sword" or profiles[6]["weapon_guid"] != 4091733801493987324:
        raise ValueError("curved sword weapon mismatch")

    if profiles[7]["key"] != "dead_tide_great_curved_sword" or profiles[7].get("costume_source_view_guid") != RISEN_GREATAXE_VIEW:
        raise ValueError("great curved sword costume mismatch")

    r9 = profiles[8]
    if r9["key"] != "dead_tide_crossbow" or r9["weapon_guid"] != 4385191011019394010 or r9["offhand_guid"] != 2933674342037871266 or r9.get("private_weapon_slot") != "offhand" or r9.get("combat_style") != 2:
        raise ValueError("dead_tide_crossbow must use deadTideKnifeData mainhand and pruned deadTiderCrossBowData offhand")
    if r9.get("blocked_actions") != [2189899596957199823]:
        raise ValueError("crossbow broken close-range action must stay blocked")

    r10 = profiles[9]
    if r10["key"] != "dead_tide_bruiser" or FIRE_INFUSION_AFFIX in (r10.get("additional_affixes") or []):
        raise ValueError("dead_tide_bruiser must not carry fire infusion")

    p10 = profiles[10]
    if p10["key"] != "inquisitor_staff" or p10["weapon_guid"] != 1394824603177888154 or p10.get("costume_source_view_guid") != INQUISITOR_VIEW or p10.get("combat_style") != 2 or p10.get("is_generic"):
        raise ValueError("inquisitor_staff configuration mismatch")
    if sorted(p10.get("blocked_actions") or []) != sorted(STAFF_MISSING_SPAWN_ACTIONS):
        raise ValueError("inquisitor_staff spell actions with missing spawn prototypes must stay blocked")

    p11 = profiles[11]
    if p11["key"] != "duelist_rapier" or p11["npc_template_guid"] != 3530714546651076487 or p11["weapon_guid"] != 2394601029858631339 or p11["view_template_guid"] != DUELIST_VIEW or p11["character_type"] != 21:
        raise ValueError("duelist_rapier configuration mismatch")

    p12 = profiles[12]
    if p12["key"] != "cave_greathammer" or p12["npc_template_guid"] != 2560689218566558532 or p12["weapon_guid"] != 2556205555541014452 or p12["view_template_guid"] != CAVE_HAMMER_VIEW or p12["character_type"] != 21:
        raise ValueError("cave_greathammer configuration mismatch")

    p13 = profiles[13]
    if p13["key"] != "brute_female" or not p13.get("is_generic") or p13["weapon_guid"] != 0 or p13["offhand_guid"] != 0 or p13["view_template_guid"] != BRUTE_FEMALE_VIEW or p13["character_type"] != 17:
        raise ValueError("brute_female generic configuration mismatch")

    private_count = sum(1 for p in profiles if has_private_weapon(p))
    if private_count != 8:
        raise ValueError(f"Expected 8 private weapons (5 prior + 3 new humanoid reaction bindings), got {private_count}")


def main():
    bindings = json.loads((TASK / "research/enemy-restoration/bindings.json").read_text(encoding="utf8"))
    rooms = json.loads((TASK / "research/third-trial/rooms.json").read_text(encoding="utf8"))
    validate(bindings, rooms)

    faults = []
    for label in ("duplicate_key", "old_room6", "wrong_room9_slot", "risen_affix", "bruiser_fire_infusion", "room_mismatch", "missing_halberd_reaction", "faction_mismatch", "generic_weapon", "staff_spell_unblocked", "brute_boss_affix"):
        b, r = copy.deepcopy(bindings), copy.deepcopy(rooms)
        if label == "duplicate_key":
            b["profiles"][5]["key"] = b["profiles"][4]["key"]
        elif label == "old_room6":
            b["profiles"][5]["key"] = "keeper_sword_shield_right"
            r["stages"][0]["secondary_profile_key"] = "keeper_sword_shield_right"
        elif label == "wrong_room9_slot":
            b["profiles"][8].pop("private_weapon_slot", None)
        elif label == "risen_affix":
            b["profiles"][2]["additional_affixes"].append(FACTION_RISEN_AFFIX)
        elif label == "bruiser_fire_infusion":
            b["profiles"][9]["additional_affixes"].append(FIRE_INFUSION_AFFIX)
        elif label == "room_mismatch":
            r["stages"][1]["secondary_profile_key"] = "keeper_sword_shield_left"
        elif label == "missing_halberd_reaction":
            b["profiles"][0]["parried_hit_reaction_guid"] = 0
        elif label == "faction_mismatch":
            b["profiles"][11]["enemy_faction"] = 16384
        elif label == "generic_weapon":
            b["profiles"][13]["weapon_guid"] = 123
        elif label == "staff_spell_unblocked":
            b["profiles"][10]["blocked_actions"] = b["profiles"][10]["blocked_actions"][1:]
        else:
            b["profiles"][13]["additional_affixes"].append(PRISONNER_BRUTE_BOSS_AFFIX)
        try:
            validate(b, r)
        except ValueError:
            faults.append(label)
        else:
            raise AssertionError(f"Fault was accepted: {label}")

    print(f"PASS: T-040 bindings & 7-room dual-enemy manifest validated (14 unique profiles, 7 rooms / 81 spawners, 8 private weapons, {len(faults)} rejected fault cases)")


if __name__ == "__main__":
    main()
