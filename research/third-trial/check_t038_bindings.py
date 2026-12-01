"""Validate T-038 restored-enemy bindings and third-trial room alignment (offline, no hashes)."""
import copy
import json
from pathlib import Path

TASK = Path(__file__).resolve().parents[2]
FACTION_RISEN_AFFIX = 1088964236333637769
FIRE_INFUSION_AFFIX = 1369230947554964141
INQUISITOR_VIEW = 1179561040136451724
KEEPER_VIEW_BLACK = 3921529471912811674
KEEPER_BOSS_VIEW = 245547919822075436
KEEPER_GS_BOSS_VIEW = 383052750050437675
RISEN_GREATAXE_VIEW = 2296993486721618178


def has_private_weapon(profile):
    return bool(profile.get("blocked_actions")) or (profile.get("parried_hit_reaction_guid", 0) > 0) or (profile.get("recoil_reaction_guid", 0) > 0)


def validate(bindings, rooms):
    if bindings.get("schema_version") != 1 or bindings.get("steam_build_id") != "22928553":
        raise ValueError("Unexpected schema_version or steam_build_id")
    profiles = bindings.get("profiles") or []
    stages = rooms.get("stages") or []
    if len(profiles) != 10 or len(stages) != 10:
        raise ValueError("Expected exact 10 restored profiles and 10 stages")

    keys = [p["key"] for p in profiles]
    if len(set(keys)) != 10:
        raise ValueError("Duplicate profile key")
    if "keeper_sword_shield_right" in keys:
        raise ValueError("Deprecated duplicate keeper_sword_shield_right still present")
    if keys != [s["profile_key"] for s in stages]:
        raise ValueError("Rooms stage profile_key sequence diverges from bindings profiles")

    if bindings.get("source_qdb_sha256") != rooms.get("source_qdb_sha256"):
        raise ValueError("Bindings and rooms QDB identifiers differ")

    for p in profiles:
        affixes = p.get("additional_affixes") or []
        if FACTION_RISEN_AFFIX in affixes:
            raise ValueError(f"Forbidden FactionRisen affix in {p['key']}")

    if profiles[0]["key"] != "inquisitor_halberd" or profiles[0].get("costume_source_view_guid") != INQUISITOR_VIEW:
        raise ValueError("Room 1 halberd costume mismatch")
    if profiles[0].get("parried_hit_reaction_guid") != 2167118018878239289 or profiles[0].get("recoil_reaction_guid") != 2092594356886952694:
        raise ValueError("Room 1 halberd reaction bindings missing")

    if profiles[1]["key"] != "inquisitor_greatsword" or profiles[1].get("costume_source_view_guid") != KEEPER_VIEW_BLACK:
        raise ValueError("Room 2 inquisitor_greatsword costume mismatch")

    if profiles[3]["key"] != "keeper_greatsword" or profiles[3]["view_template_guid"] != KEEPER_GS_BOSS_VIEW or profiles[3]["enemy_faction"] != 32768:
        raise ValueError("Room 4 keeper_greatsword official view/faction mismatch")
    if profiles[4]["key"] != "keeper_sword_shield_left" or profiles[4]["view_template_guid"] != KEEPER_BOSS_VIEW or profiles[4]["enemy_faction"] != 32768:
        raise ValueError("Room 5 keeper_sword_shield_left official view/faction mismatch")

    r6 = profiles[5]
    if r6["key"] != "inquisitor_double_daggers" or r6["npc_template_guid"] != 1566415545170177120 or r6["weapon_guid"] != 1552071003108639402:
        raise ValueError("Room 6 must be inquisitor_double_daggers")
    if r6.get("costume_source_view_guid") != INQUISITOR_VIEW or r6.get("parried_hit_reaction_guid") != 2122162585542657617 or r6.get("recoil_reaction_guid") != 1496781608746759672:
        raise ValueError("Room 6 double daggers costume/reaction mismatch")

    if profiles[6]["key"] != "dead_tide_curved_sword" or profiles[6]["weapon_guid"] != 4091733801493987324:
        raise ValueError("Room 7 curved sword weapon mismatch")

    if profiles[7]["key"] != "dead_tide_great_curved_sword" or profiles[7].get("costume_source_view_guid") != RISEN_GREATAXE_VIEW:
        raise ValueError("Room 8 great curved sword costume mismatch")

    r9 = profiles[8]
    if r9["key"] != "dead_tide_crossbow" or r9["weapon_guid"] != 4385191011019394010 or r9["offhand_guid"] != 2933674342037871266 or r9.get("private_weapon_slot") != "offhand" or r9.get("combat_style") != 2:
        raise ValueError("Room 9 must use deadTideKnifeData mainhand and pruned deadTiderCrossBowData offhand")
    if r9.get("blocked_actions") != [2189899596957199823]:
        raise ValueError("Room 9 crossbow broken close-range action must stay blocked")

    r10 = profiles[9]
    if r10["key"] != "dead_tide_bruiser" or FIRE_INFUSION_AFFIX in (r10.get("additional_affixes") or []):
        raise ValueError("Room 10 dead_tide_bruiser must not carry fire infusion")

    private_count = sum(1 for p in profiles if has_private_weapon(p))
    if private_count != 5:
        raise ValueError(f"Expected 5 private weapons (rooms 1, 2, 6, 9[offhand], 10), got {private_count}")


def main():
    bindings = json.loads((TASK / "research/enemy-restoration/bindings.json").read_text(encoding="utf8"))
    rooms = json.loads((TASK / "research/third-trial/rooms.json").read_text(encoding="utf8"))
    validate(bindings, rooms)

    faults = []
    for label in ("duplicate_key", "old_room6", "wrong_room9_slot", "risen_affix", "bruiser_fire_infusion", "room_mismatch", "missing_halberd_reaction"):
        b, r = copy.deepcopy(bindings), copy.deepcopy(rooms)
        if label == "duplicate_key":
            b["profiles"][5]["key"] = b["profiles"][4]["key"]
        elif label == "old_room6":
            b["profiles"][5]["key"] = "keeper_sword_shield_right"
            r["stages"][5]["profile_key"] = "keeper_sword_shield_right"
        elif label == "wrong_room9_slot":
            b["profiles"][8].pop("private_weapon_slot", None)
        elif label == "risen_affix":
            b["profiles"][2]["additional_affixes"].append(FACTION_RISEN_AFFIX)
        elif label == "bruiser_fire_infusion":
            b["profiles"][9]["additional_affixes"].append(FIRE_INFUSION_AFFIX)
        elif label == "room_mismatch":
            r["stages"][5]["profile_key"] = "keeper_sword_shield_left"
        else:
            b["profiles"][0]["parried_hit_reaction_guid"] = 0
        try:
            validate(b, r)
        except ValueError:
            faults.append(label)
        else:
            raise AssertionError(f"Fault was accepted: {label}")

    print(f"PASS: T-038 bindings & rooms validated (10 unique profiles, 5 private weapons, {len(faults)} rejected fault cases)")


if __name__ == "__main__":
    main()
