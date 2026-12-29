#!/usr/bin/env python3
"""Stage Arena source inputs byte-for-byte; derive a lossless PNG for Unity."""
import argparse
import csv
import ctypes
import ctypes.util
import hashlib
import json
import math
from pathlib import Path
import tempfile
import struct
import zlib

from adapt_upgrades import adapt_upgrades
from map_dressing import SOURCE as DRESSING_SOURCE, OUTPUT as DRESSING_LAYOUT, PROPS as DRESSING_PROPS, dressing_layout, verify_river_sources

PORT = Path(__file__).resolve().parent
REPO = PORT.parents[1]
OUT = PORT / "Assets" / "Rubezh" / "Imported"
ARENA_THREE = "ports/unity/Art/Map/arena_three_lane.json"
THREE_MINIMAP = "ports/unity/Art/Map/arena_three_minimap.json"
THREE_NEUTRALS = "ports/unity/Art/Map/arena_three_neutrals.json"
WOODLAND = "ports/unity/Art/Map/woodland.json"
TRAIL_WEBP = "prototypes/ratibor_sandbox/assets/free_map_art/lane_base.webp"
TRAIL_PNG = "ports/unity/Art/Map/lane_base.png"
UPGRADE_LAYOUT = "ports/unity/Art/Map/upgrade_choices.json"
MINIMAP_LAYOUT = "ports/unity/Art/Map/minimap.json"
NEUTRAL_LAYOUT = "ports/unity/Art/Map/neutrals.json"
WOODLAND_ROOT = "prototypes/ratibor_sandbox/assets/rubezh_forest"
CREDITS = "prototypes/ratibor_sandbox/assets/free_map_art/README.md"

SURFACES = "prototypes/ratibor_sandbox/assets/rubezh_textures/"
PAINTED = ("sandstone", "meadow", "canopy", "basalt")
ORIGINAL_PNG = ("loam", "oak", "current", "inlay")
# Use the already licensed CC0 material triplets (not new external downloads).
# Lane albedo keeps its existing path so the trail and terrain share one texture.
PBR_SOURCE = "prototypes/ratibor_sandbox/assets/free_map_art/"
PBR_OUTPUT = "ports/unity/Art/Map/PBR/"
PBR_SETS = ("lane", "forest", "pavers", "moss", "wood")
PBR_CHANNELS = ("base", "normal", "orm")
PBR_CONVERSIONS = {
    PBR_SOURCE + name + "_" + channel + ".webp":
        TRAIL_PNG if (name, channel) == ("lane", "base")
        else PBR_OUTPUT + name + "_" + channel + ".png"
    for name in PBR_SETS for channel in PBR_CHANNELS
}
TEXTURE_CONVERSIONS = {**PBR_CONVERSIONS, **{
    SURFACES + name + ".webp": "ports/unity/Art/Map/" + name + ".png" for name in PAINTED
}}


TEXT_HEADER = ["keys", "ru", "en", "id", "tl", "zh_CN"]
OBJECTIVE_KEYS = {
    "UNITY_GUARDIAN_" + key for key in
    ("SOON", "AVAILABLE", "DANGER", "CHOOSE", "PUSH", "BANNER", "RIVAL",
     "ROUTE_LEFT", "ROUTE_CENTER", "ROUTE_RIGHT")
} | {"UNITY_SPIRIT_REWARD", "UNITY_CAMP_HASTE", "UNITY_CAMP_HEAL", "UNITY_CAMP_MINOR", "UNITY_CAMP_PURPLE", "UNITY_CAMP_ORANGE", "UNITY_CAMP_SPECIAL",
     "UNITY_TURTLE_NAME", "UNITY_TURTLE_REWARD", "UNITY_TURTLE_AVAILABLE", "UNITY_TURTLE_SOON",
     "UNITY_RETRIBUTION", "UNITY_INVASION_DANGER", "UNITY_LORD_NAME", "UNITY_LORD_SOON", "UNITY_LORD_AVAILABLE", "UNITY_LORD_DANGER", "UNITY_LORD_PUSH", "UNITY_LORD_RIVAL"}
OBJECTIVE_PLACEHOLDERS = {"UNITY_GUARDIAN_SOON", "UNITY_GUARDIAN_CHOOSE",
                          "UNITY_GUARDIAN_PUSH", "UNITY_GUARDIAN_BANNER", "UNITY_TURTLE_SOON", "UNITY_LORD_SOON", "UNITY_LORD_PUSH"}
LOBBY_KEYS = {"UNITY_LOBBY_" + key for key in
              ("NAME", "MODE", "HEROES", "ALL", "CLASSES", "POSITIONS", "SELECT",
               "PLAY", "STORY", "PROLOGUE", "TANK", "FIGHTER",
               "MARKSMAN", "ASSASSIN", "SUPPORT", "MAGE")}
LOBBY_KEYS.update("UNITY_UPDATE_" + key for key in
                  ("VERSION", "CHECK", "CHECKING", "AVAILABLE", "DOWNLOAD", "LOADING",
                   "VERIFY", "INSTALL", "PERMISSION", "CONFIRM", "INSTALLING", "CURRENT",
                   "UNAVAILABLE"))
LOBBY_KEYS.update("UNITY_POSITION_" + key for key in ("EXP", "GOLD", "MID", "JUNGLE", "ROAM"))
LOBBY_KEYS.update((
    "UNITY_LIVE_HP", "UNITY_LIVE_SHIELD", "UNITY_LIVE_ATTACK", "UNITY_LIVE_RATE",
    "UNITY_LIVE_RANGE", "UNITY_LIVE_SPEED", "UNITY_LIVE_CRIT", "UNITY_LIVE_STEAL",
    "UNITY_LIVE_PHYSICAL", "UNITY_LIVE_MAGIC", "UNITY_LIVE_HIT_NOTE", "UNITY_LIVE_GUARD_NOTE",
    "UNITY_ATTRIBUTES", "UNITY_ATTR_LEVEL", "UNITY_ATTR_BARE", "UNITY_ATTR_BUILD",
    "UNITY_ATTR_ALLY", "UNITY_ATTR_COMPARE", "UNITY_ATTR_OFFENSE", "UNITY_ATTR_DEFENSE",
    "UNITY_ATTR_SURVIVAL", "UNITY_ATTR_DPS", "UNITY_ATTR_CDR", "UNITY_ATTR_GUARD",
    "UNITY_ATTR_PHYSICAL", "UNITY_ATTR_MAGIC", "UNITY_ATTR_HINT", "UNITY_ATTR_NOTE",
    "UNITY_ATTR_SOURCE", "UNITY_ATTR_PLAN",
))
LOBBY_KEYS.update("UNITY_HOME_" + key for key in
                  ("BATTLE", "MODES", "LOADING", "RETRY", "CHOOSE", "STORY", "INTRO", "LESSONS",
                   "WATCH", "RECORDING", "NO_REPLAY"))
LOBBY_KEYS.update((
    "UNITY_PICK_MELEE", "UNITY_PICK_MID", "UNITY_PICK_LONG",
    "UNITY_PICK_OVERVIEW", "UNITY_PICK_DETAILS", "UNITY_PICK_TIP_ISKRA",
    "UNITY_PICK_TIP_GRANIT", "UNITY_PICK_TIP_LADA", "UNITY_PICK_TIP_STRIZH",
    "UNITY_PICK_TIP_MGLA", "UNITY_PICK_TIP_TIKHON", "UNITY_PICK_TIP_OMELA",
    "UNITY_PICK_TIP_GORN", "UNITY_PICK_TIP_RATIBOR", "UNITY_PICK_TIP_VEYA",
    "UNITY_PICK_TIP_KLIN", "UNITY_PICK_TIP_ASTERIA", "UNITY_LEARN_STEP",
    "UNITY_LEARN_MOVE", "UNITY_LEARN_ATTACK", "UNITY_LEARN_BOLT",
    "UNITY_LEARN_SPEAR", "UNITY_LEARN_RIGHT", "UNITY_LEARN_LEFT",
    "UNITY_LEARN_RESTART", "UNITY_LEARN_JOURNAL", "UNITY_LEARN_WAIT",
    "UNITY_LEARN_DRILLS", "UNITY_LEARN_COMPARE", "UNITY_SHOP_PICK",
    "UNITY_SHOP_EQUIPPED", "UNITY_SHOP_REFINED", "UNITY_SHOP_REFORGE",
    "UNITY_SHOP_OWNED", "UNITY_SHOP_SUGGEST", "UNITY_SHOP_NONE",
    "UNITY_SHOP_DOWN", "UNITY_FIGHT_RESPAWN", "UNITY_FIGHT_CANCEL",
    "UNITY_FIGHT_STUN", "UNITY_FIGHT_ROOT", "UNITY_FIGHT_TAUNT",
    "UNITY_FIGHT_SLOW", "UNITY_FIGHT_FINISH", "UNITY_FIGHT_TOWER",
    "UNITY_FIGHT_PING", "UNITY_END_ASSISTS", "UNITY_END_BLUE",
    "UNITY_END_RED", "UNITY_END_TEAMS", "UNITY_END_SUMMARY",
    "UNITY_END_WATCH", "UNITY_END_RESTART", "UNITY_END_REPLACE",
    "UNITY_END_PAUSED", "UNITY_END_LEAVE", "UNITY_END_DAMAGE",
    "UNITY_UPDATE_FAILED", "UNITY_QA_MEAN", "UNITY_QA_EMPTY",
))
LOBBY_KEYS.update(("UNITY_DIAGNOSTICS", "UNITY_TRY_ABILITY", "HD_NEAR", "HD_FULL"))
LOBBY_KEYS.update(("UNITY_QA_REPORT", "UNITY_QA_COPIED", "UNITY_QA_COPY_FAILED"))
LOBBY_KEYS.update(("HD_GRAPHICS", "UNITY_QA_FPS_CAP", "UNITY_QA_STRESS_START", "UNITY_QA_STRESS_JADE", "UNITY_QA_STRESS_COPY", "UNITY_QA_STRESS_MODE",
                   "UNITY_QA_STRESS_STOP", "UNITY_QA_STRESS_NEXT", "UNITY_QA_AUTO_UPLOAD_ON", "UNITY_QA_AUTO_UPLOAD_OFF"))
LOBBY_KEYS.update(("UNITY_LOBBY_SPECTATE", "UNITY_LOBBY_REPLAY", "UNITY_REPLAY_UNAVAILABLE",
                   "UNITY_REPLAY_MODE", "UNITY_SPECTATE_MODE", "UNITY_VIEW_PAUSE", "UNITY_VIEW_RESUME",
                   "UNITY_VIEW_MENU", "UNITY_REPLAY_DIVERGED", "UNITY_VIEW_BLUE_WIN", "UNITY_VIEW_RED_WIN"))
HINT_KEYS = {"UNITY_HINT_SKILL_" + ability + "_NAME" for ability in (
    "VEYA_DART", "VEYA_STEP", "VEYA_VOLLEY",
    "KLIN_RUSH", "KLIN_CUT", "KLIN_END",
    "ASTERIA_STAR", "ASTERIA_WEB", "ASTERIA_HOLE",
    "BOLT", "CHAIN", "FIELD",
    "GRANIT_RAM", "GRANIT_SKIN", "GRANIT_QUAKE",
    "LADA_LEAP", "LADA_BITE", "LADA_HOWL",
    "STRIZH_ARROW", "STRIZH_ROLL", "STRIZH_WIND",
    "MGLA_SHADOW", "MGLA_STRIKE", "MGLA_FADE",
    "TIKHON_PRAYER", "TIKHON_WARD", "TIKHON_WORD",
    "OMELA_THORN", "OMELA_VINES", "OMELA_POOL",
    "GORN_HAMMER", "GORN_HEAT", "GORN_ANVIL",
    "RATIBOR_SPEAR", "RATIBOR_CHARGE", "RATIBOR_CRY",
)}
# The Unity-only HUD and hero cards live beside the lobby. Keep the
# shared CSV identical to the resources shipped by the legacy client.
# Gameplay 3.0. Validate all five client languages during content preparation.
LOBBY_KEYS.update("""
AIM_LASTHIT_TRIAL CAMP_BUFF CAMP_CHECK CAMP_MAIN_REWARD CAMP_ORANGE CAMP_OWNER CAMP_PURPLE
CAMP_READY_AT CAMP_RESPAWN CORE_BEHIND CORE_EQUAL CORE_LEAD CORE_REPAIR CORE_TIMEOUT CTL_LAST_POINT
CTL_RETURN CTL_WAVE EX3_ABORT EX3_ABSORB EX3_ATTACK1 EX3_ATTACK2 EX3_ATTACK3 EX3_ATTACK4 EX3_ATTACK5
EX3_BACK EX3_BLOCK EX3_CENTER EX3_CHAIN EX3_CHOOSE EX3_CLEARED EX3_COMPLETE EX3_DASH EX3_DODGE
EX3_EARLY EX3_END_Ally EX3_END_Chapter EX3_END_Cleared EX3_END_Core EX3_END_Draw EX3_END_Giant
EX3_END_Health EX3_END_Hero EX3_END_Kills EX3_END_None EX3_END_Retreat EX3_END_Time EX3_END_Tower
EX3_FIELD EX3_FIRST EX3_GUARD EX3_HEAL EX3_HIDE EX3_HITS EX3_HOLD EX3_HOOK EX3_LAST EX3_LATE EX3_LEAP
EX3_LEFT EX3_LESS EX3_MIRROR EX3_NEAR EX3_NEXT EX3_NEXT_gorn EX3_NEXT_granit EX3_NEXT_klin
EX3_NEXT_lada EX3_NEXT_mgla EX3_NEXT_omela EX3_NEXT_strizh EX3_NEXT_veya EX3_Q_asteria EX3_Q_gorn
EX3_Q_granit EX3_Q_iskra EX3_Q_klin EX3_Q_lada EX3_Q_mgla EX3_Q_omela EX3_Q_ratibor EX3_Q_strizh
EX3_Q_tikhon EX3_Q_veya EX3_REMATCH EX3_REPAIR EX3_REVIVE EX3_RIVAL EX3_ROLL EX3_SAFE EX3_SERIES
EX3_SHIELD EX3_SPACE EX3_STEP EX3_TICKS EX3_TIED EX3_TRAP EX3_UNIT0 EX3_UNIT1 EX3_UNIT2 EX3_UNIT3
EX3_UNIT4 EX3_UNITS EX3_YOU EXEC_IN EXEC_OUT EXEC_RELEASE FIELDEXIT_AGAIN FIELDEXIT_ANGLE0
FIELDEXIT_ANGLE1 FIELDEXIT_ANGLE2 FIELDEXIT_ESCAPED FIELDEXIT_FALLEN FIELDEXIT_GUIDE FIELDEXIT_LATE
FIELDEXIT_LESSON FIELDEXIT_LOCAL FIELDEXIT_NEXT FIELDEXIT_NOW FIELDEXIT_OFFER FIELDEXIT_SHORT
FIELDEXIT_START FIELDEXIT_TITLE FIELDEXIT_TOOSOON FIELDEXIT_TOWARD FIELDEXIT_UNAVAILABLE
FIELDKIT_ASTERIA FIELDKIT_ATTACK FIELDKIT_AT_CLEAR FIELDKIT_AT_CREEP FIELDKIT_AT_HERO
FIELDKIT_AT_OTHER FIELDKIT_AT_WALL FIELDKIT_BASE FIELDKIT_B_ASTERIA FIELDKIT_B_GORN FIELDKIT_B_GRANIT
FIELDKIT_B_ISKRA FIELDKIT_B_KLIN FIELDKIT_B_LADA FIELDKIT_B_MGLA FIELDKIT_B_OMELA FIELDKIT_B_RATIBOR
FIELDKIT_B_STRIZH FIELDKIT_B_TIKHON FIELDKIT_B_VEYA FIELDKIT_CHARGE FIELDKIT_CHECK FIELDKIT_EXIT
FIELDKIT_EXPECTED FIELDKIT_EXPERIMENT FIELDKIT_GORN FIELDKIT_GRANIT FIELDKIT_HOW_ASTERIA
FIELDKIT_HOW_GORN FIELDKIT_HOW_GRANIT FIELDKIT_HOW_ISKRA FIELDKIT_HOW_KLIN FIELDKIT_HOW_LADA
FIELDKIT_HOW_MGLA FIELDKIT_HOW_OMELA FIELDKIT_HOW_RATIBOR FIELDKIT_HOW_STRIZH FIELDKIT_HOW_TIKHON
FIELDKIT_HOW_VEYA FIELDKIT_INTERCEPT FIELDKIT_ISKRA FIELDKIT_KLIN FIELDKIT_LAB_ASTERIA
FIELDKIT_LAB_GORN FIELDKIT_LAB_GRANIT FIELDKIT_LAB_ISKRA FIELDKIT_LAB_KLIN FIELDKIT_LAB_LADA
FIELDKIT_LAB_MGLA FIELDKIT_LAB_OMELA FIELDKIT_LAB_RATIBOR FIELDKIT_LAB_STRIZH FIELDKIT_LAB_TIKHON
FIELDKIT_LAB_VEYA FIELDKIT_LADA FIELDKIT_LOCAL FIELDKIT_MATCH FIELDKIT_MGLA FIELDKIT_OMELA
FIELDKIT_RATIBOR FIELDKIT_REFUND FIELDKIT_REGEN FIELDKIT_SPENT FIELDKIT_STOP FIELDKIT_STREAK
FIELDKIT_STRIZH FIELDKIT_SWITCH FIELDKIT_TIKHON FIELDKIT_VEYA FIELDKIT_WAIT FIELDKIT_WHY_CHANNEL
FIELDKIT_WHY_EARLY FIELDKIT_WHY_GUARD FIELDKIT_WHY_LOST FIELDKIT_WHY_MISS FIELDKIT_WHY_ORDER
FIELDKIT_WHY_OVERLAP FIELDKIT_WHY_RANGE FIELDKIT_WHY_SHIELD FIELDKIT_WHY_SHORTAGE FIELDKIT_WHY_SIDE
FIELDKIT_WHY_SPLIT FIELDKIT_WHY_TARGET FIELDKIT_WHY_WALL FIELDKIT_WHY_WINDOW FIELDPLAN_ACCEPT
FIELDPLAN_ASSUME FIELDPLAN_BAN FIELDPLAN_BONUS FIELDPLAN_BOTH FIELDPLAN_CANCEL FIELDPLAN_CAP
FIELDPLAN_CHOICE FIELDPLAN_CONFIRM FIELDPLAN_CREDITS FIELDPLAN_CYCLES FIELDPLAN_DONE
FIELDPLAN_FORECAST FIELDPLAN_GAP FIELDPLAN_GIFT_RULE FIELDPLAN_HIT FIELDPLAN_JUNGLE FIELDPLAN_JUNGLE2
FIELDPLAN_LANER FIELDPLAN_LANER2 FIELDPLAN_LEFT FIELDPLAN_MOVE FIELDPLAN_NEED FIELDPLAN_OFFER
FIELDPLAN_OPEN FIELDPLAN_PATH0 FIELDPLAN_PATH1 FIELDPLAN_PATH2 FIELDPLAN_PATH3 FIELDPLAN_PATH4
FIELDPLAN_PICK FIELDPLAN_PIN FIELDPLAN_POOL FIELDPLAN_QUEUE FIELDPLAN_RESERVE FIELDPLAN_ROAM
FIELDPLAN_ROAM2 FIELDPLAN_SERIES FIELDPLAN_SKIP FIELDPLAN_SLOTS FIELDPLAN_SOLO FIELDPLAN_STALE
FIELDPLAN_STAY FIELDPLAN_STOP FIELDPLAN_SWAP FIELDPLAN_TEAM FIELDPLAN_UNPIN FIELDPLAN_VACANT
FIELDPLAN_WAIT FIELD_ACCOUNT FIELD_ACK FIELD_CD FIELD_CONNECT FIELD_CONTROL FIELD_COST FIELD_DEAD
FIELD_END FIELD_END_NOTE FIELD_EXIT FIELD_EXPIRED FIELD_FOREST FIELD_HERO FIELD_INCOME FIELD_LEARN
FIELD_LOSSES FIELD_LOW FIELD_MISMATCH FIELD_MISS FIELD_MOVE FIELD_PINNED FIELD_PP FIELD_QUIET
FIELD_RANK FIELD_READY FIELD_REST FIELD_SAVED FIELD_SECTORS FIELD_TARGET FIELD_TOWER FIELD_VERIFIED
FIELD_WAVE GRACH_ALONE GRACH_COVERED GRACH_FALLEN GRACH_HOOKED GRACH_LATE GRACH_MISS GRACH_MODE
GRACH_PASSED GRACH_READY GRACH_RULE GRACH_TARGET GRACH_WARD LANE_COVER LANE_UNCOVERED LORD_LEAD
LORD_PRESS OBJECTIVE_THRESHOLD RALLY_BUSY RALLY_CANCEL RALLY_DEFEND RALLY_JOIN RALLY_PLACE RALLY_READY
RALLY_RIVER RALLY_SIEGE RALLY_TITLE RALLY_WAVE RIV_CANCEL RIV_CLAIM RIV_CONFIRM RIV_CONTEST
RIV_EXPERIMENT RIV_INVALID RIV_OFF RIV_POST RIV_REMOVE RIV_REVEAL RIV_WATCH SC_CAUTION SC_ENTER
SC_FINISH SC_FIRE SC_LAYOUT SC_LOOK SC_NEAR SC_NEXT SC_RESULT_0 SC_RESULT_1 SC_RESULT_2 SC_RESULT_3
SC_RESULT_4 SC_RESULT_5 SC_RESULT_6 SC_RESULT_7 SC_TITLE SC_UNSUPPORTED SC_WAIT WALK_TIME WALK_UNKNOWN
WARD_HIT WARD_TITLE WAVE_ARRIVE WAVE_FOUR WAVE_NEXT WAVE_SUPER WAVE_THREE
""".split())
LOBBY_KEYS.update("SHOP_" + key for key in (
    "FAIL_GOLD", "FAIL_DUPLICATE", "FAIL_FULL", "FAIL_RECIPE", "FAIL_REFORGED", "REFORGE", "REFINE_INFO",
    "BUY", "SHORT", "PLAN", "HEALING", "MAGIC", "ATTACK"))
LOBBY_KEYS.update(f"SHOP_EFFECT_{index}" for index in range(1,10))
LOBBY_KEYS.update("TRAIT_"+key for key in (
    "GRANIT", "RATIBOR", "MGLA", "ISKRA", "OMELA", "STRIZH", "LADA", "GORN", "TIKHON",
    "VEYA", "KLIN", "ASTERIA", "BARRIER_BLOCKED", "GUARD", "TRAP", "BARRIER", "RESCUE", "HEAL_LEFT"))
LOBBY_KEYS.update(f"HERO_{hero}_NAME" for hero in ("VEYA","KLIN","ASTERIA"))
for skill in ("VEYA_DART", "VEYA_STEP", "VEYA_VOLLEY", "KLIN_RUSH", "KLIN_CUT", "KLIN_END",
              "ASTERIA_STAR", "ASTERIA_WEB", "ASTERIA_HOLE"):
    LOBBY_KEYS.update((f"SKILL_{skill}_NAME",f"SKILL_{skill}_SHORT",f"DESC_{skill}"))
LOBBY_KEYS.update((
    "PLAN_TITLE", "PLAN_TAB0", "PLAN_TAB1", "PLAN_TAB2", "PLAN_TAB3",
    "PLAN_F0", "PLAN_F1", "PLAN_F2", "PLAN_F3", "PLAN_F4",
    "PLAN_F5", "PLAN_F6", "PLAN_F7", "PLAN_F8", "PLAN_F9",
    "PLAN_AUTO", "PLAN_S1", "PLAN_S2", "PLAN_S3", "PLAN_S4",
    "PLAN_S5", "PLAN_S6", "PLAN_S7", "PLAN_S8", "PLAN_S9",
    "PLAN_S10", "PLAN_S11", "PLAN_HINT0", "PLAN_HINT1", "PLAN_HINT2",
    "PLAN_HINT3", "PLAN_HINT4", "PLAN_HINT5", "PLAN_HINT6", "PLAN_HINT7",
    "PLAN_HINT8", "PLAN_HINT9", "PLAN_HINT10", "PLAN_HINT11", "PLAN_JUNGLE",
    "PLAN_2_0", "PLAN_2_1", "PLAN_2_2", "PLAN_2_3", "PLAN_2_4",
    "PLAN_2_5", "PLAN_2_6", "PLAN_3_0", "PLAN_3_1", "PLAN_3_2",
    "PLAN_4_0", "PLAN_4_1", "PLAN_4_2", "PLAN_5_0", "PLAN_5_1",
    "PLAN_5_2", "PLAN_6_0", "PLAN_6_1", "PLAN_6_2", "PLAN_7_0",
    "PLAN_7_1", "PLAN_7_2", "PLAN_8_0", "PLAN_8_1", "PLAN_8_2",
    "PLAN_8_3", "PLAN_9_0", "PLAN_9_1", "PLAN_9_2", "PLAN_9_3",
    "PLAN_9_4", "PLAN_ROAM", "PLAN_ROAM0", "PLAN_ROAM1", "PLAN_ROAM2",
    "PLAN_ROAM3", "PLAN_ITEMS", "PLAN_MAP0", "PLAN_MAP1", "PLAN_MAP2",
    "PLAN_MAP3", "PLAN_MAP4", "PLAN_BAN", "PLAN_DRAFT", "PLAN_LOCK",
    "PLAN_RESET", "PLAN_SAVE", "PLAN_REGEN", "PLAN_CLOAK", "UNITY_REVIEW_OPEN",
    "UNITY_REVIEW_SCORE", "UNITY_REVIEW_FIGHT", "UNITY_REVIEW_GUARD", "UNITY_REVIEW_INCOME", "UNITY_REVIEW_TARGETS",
    "UNITY_REVIEW_PARTICIPATION", "UNITY_REVIEW_DAMAGE_SHARE", "UNITY_REVIEW_CONTROL", "UNITY_REVIEW_TAKEN", "UNITY_REVIEW_RATE",
    "UNITY_REVIEW_SHARE", "UNITY_REVIEW_STRUCTURES", "UNITY_REVIEW_NEUTRALS", "UNITY_REVIEW_WAVES", "UNITY_REVIEW_FIGHT_NOTE",
    "UNITY_REVIEW_GUARD_NOTE", "UNITY_REVIEW_INCOME_NOTE", "UNITY_REVIEW_TARGETS_NOTE",
))
LOBBY_KEYS.update(("PLAN_PREFS", "PLAN_FIRST", "PLAN_SECOND", "PLAN_HISTORY", "PLAN_PREFERENCE", "PLAN_PLAY_AS"))
LOBBY_KEYS.update((
    "UNITY_REPLAY_KILL", "UNITY_REPLAY_DEATH", "UNITY_REPLAY_TOWER", "UNITY_REPLAY_RIVER",
    "UNITY_REPLAY_GUARDIAN", "UNITY_REPLAY_SIEGE", "UNITY_REPLAY_SEEK", "UNITY_REPLAY_STOP",
    "UNITY_REPLAY_LAST", "UNITY_REPLAY_SEEKING",
))
LOBBY_KEYS.update(("PLAN_F10", "PLAN_10_0", "PLAN_10_1", "PLAN_10_2", "PLAN_HUNT0", "PLAN_HUNT1", "PLAN_HUNT2"))
LOBBY_KEYS.update(("PLAN_MANA", "PLAN_ENERGY", "PLAN_CHARGE"))
LOBBY_KEYS.update(("PLAN_RECENT", "PLAN_REUSE", "PLAN_REUSE_NOTE", "UNITY_REVIEW_SWING", "UNITY_REVIEW_SWING_NOTE"))
LOBBY_KEYS.update(("UNITY_BOTS_RULES", "UNITY_BOTS_LEARNED", "UNITY_BOTS_COMBAT",
                   "UNITY_BOTS_TRIAL_2000", "UX_TRIAL_2000_NOTE", "UNITY_BOTS_SQUAD", "UX_SQUAD_NOTE"))
LOBBY_KEYS.update((
    "UX_SHOP_PAUSED", "UX_HOLD_RELEASE", "UX_SETTINGS", "UX_DIAGNOSTICS",
    "UX_CONTROLS", "UX_MOVE", "UX_LEARN", "UX_BASICS",
    "UX_BASICS_NOTE", "UX_COMBAT", "UX_COMBAT_NOTE", "UX_FREE",
    "UX_FREE_NOTE", "UX_BOTS", "UX_ACTIVE", "UX_WEIGHT",
    "UX_EXPERIMENT", "UX_RULES_NOTE", "UX_PROFILE_NOTE", "UX_APPLY",
    "UX_PERSONAL_REPLAY", "UX_BOT_REPLAY", "UX_BOTS_EMPTY", "UX_POSITION_NOTE",
    "UX_HISTORY_NOTE", "UX_CONFIRM_BUY", "UX_DAMAGE", "UX_HISTORY_COLUMNS",
    "UX_SUMMARY_ONLY", "UX_USUAL_POSITION", "UX_THIS_MATCH", "UX_CHANGE_POSITION",
    "UX_PLAN_SAVED", "UX_PLAY_ONCE", "UX_PLAN_LIFETIME", "UX_DRAFT_LIFETIME",
    "UX_DISCARD_PLAN", "UX_DISCARD_NOTE", "UX_EXIT_UNSAVED", "UX_KEEP_EDITING",
    "UX_RESET_TAB", "UX_BASE_TALENTS", "UX_BONUS_TOTAL", "UX_ALLIES",
    "UX_OPPONENTS", "UX_YOU", "UX_DRAFT_SELF", "UX_DRAFT_ALLY",
    "UX_DRAFT_DONE", "UX_CANCEL_DRAFT", "UX_AUTOFILL", "UX_ATTR_PERSONAL",
    "UX_ATTR_PERSONAL_NOTE", "HUD_SIGNAL_ATTACK", "HUD_SIGNAL_RETREAT", "HUD_SIGNAL_HELP",
    "HUD_SIGNAL_PLACE", "HUD_SIGNAL_SENT", "HUD_SIGNAL_WAIT", "HUD_GUIDE_CAMPS",
    "HUD_GUIDE_ROAM", "HUD_GUIDE_LANE", "HUD_GUIDE_SHOW", "HUD_GUIDE_ACTIVE",
    "HUD_UP_AUTO", "HUD_UP_HEAL", "HUD_UP_SHIELD", "HUD_UP_DURATION",
    "HUD_UP_RANGE", "HUD_UP_DAMAGE", "HUD_FAIL_FULL_HP", "HUD_FAIL_RECHARGE",
    "HUD_FAIL_CONTROL", "HUD_FAIL_TARGET", "HUD_FAIL_WALL", "HUD_FAIL_SHIELD",
    "HUD_FAIL_ANCHOR", "HUD_FAIL_BUSY", "HUD_FAIL_ELIGIBLE", "UX_NAV_AIM",
    "UX_NAV_RELEASE", "UX_NAV_CANCEL", "UX_NAV_LEAVE_CHECK", "UX_NAV_LEAVE",
    "UX_NAV_STAY", "UX_NAV_COUNTDOWN", "UX_NAV_STATS", "UX_NAV_YOU",
    "UX_NAV_GAP_NOTE", "UX_NAV_SETUP", "UX_NAV_MY_PLAN", "UX_NAV_DEFAULT",
    "UX_NAV_DRILL_RULES", "UX_NAV_NORMAL_RULES", "UX_NAV_UNRANKED", "UX_NAV_START",
    "UX_NAV_APPLY", "UX_NAV_RESTART_NOTE", "UX_NAV_CHANGED", "UX_NAV_DRILL_EXIT",
    "UX_NAV_DRILL_EXIT_CHECK", "UX_NAV_DRILL_LOSS",
))
LOBBY_KEYS.update(HINT_KEYS)
LOBBY_KEYS.update((
    "LEG_UNKNOWN", "LEG_BASIC", "LEG_RETURN", "LEG_PHYS", "LEG_MAGIC",
    "LEG_PURE", "LEG_OTHER", "LEG_CONTROL", "LEG_SHIELD", "LEG_CONSIDER",
    "LEG_HIDE", "LEG_RECAP", "LEG_FINAL", "LEG_READY", "LEG_TAP",
    "LEG_MVP", "LEG_AID", "LEG_GOALS", "LEG_SCENES", "LEG_NO_TAPE",
    "LEG_BACK", "LEG_SAVE", "LEG_GALLERY", "LEG_FILE", "LEG_FAILURE",
    "LEG_HAPTIC"
))
LOBBY_KEYS.update((
    "ART_AUTO", "ART_LOW", "ART_MEDIUM", "ART_HIGH", "ART_ULTRA",
    "ART_RES", "ART_SHAKE", "ART_FILM", "ART_ON", "ART_OFF",
    "ART_LOW_NOTE", "ART_MID_NOTE", "ART_HIGH_NOTE", "ART_TOP_NOTE", "ART_ADAPT",
    "ART_FIRST", "ART_STREAK", "ART_RISE", "ART_RESPAWN", "ART_XP",
    "ART_GOLD", "ART_FALL", "ART_GUARDIAN", "ART_VANQUISHED"
))
LOBBY_KEYS.update("UNITY_TRIAL_" + key for key in
                  ("CONDITIONS", "EASY", "MEDIUM", "HARD", "HEAL", "DASH", "HASTE", "SLOW"))
LOBBY_KEYS.update(("UNITY_SKILL_RANK", "UNITY_SKILL_TIME"))
LOBBY_KEYS.update("DRILL_" + key for key in (
    "TITLE", "MODE_0", "MODE_1", "MODE_2", "MODE_3", "MODE_4", "MODE_5", "DAMAGE", "HITS", "CASTS",
    "MISSES", "HEAL", "SHIELD", "RESPONSE", "PREVENT", "ZONES", "TOWER", "FOLLOW", "OVERLAP", "WAVE", "CANCEL", "REJECT",
    "TARGETS", "CONTROL", "VISIBLE", "HIDE", "RANGE", "COOLDOWN", "LEVEL", "RULES", "RESTORE",
    "CLEAR", "NOW", "FIRST", "TRAIT", "SHOP", "STANDARD", "RETRY", "RESUME", "CAST", "HIT",
    "RELEASED", "MISS", "STEALTH", "REVEALED", "EXPIRED", "REVEAL_ATTACK", "REVEAL_SKILL", "INPUT"
))


LOBBY_KEYS.update((
    "EP_HOME", "EP_TITLE", "EP_TRIALS", "EP_PHOTO", "EP_HUD",
    "EP_granit", "EP_mgla", "EP_asteria", "EP_LOCK", "EP_EARNED",
    "EP_PREVIEW", "EP_BASE", "EP_TRY", "EP_REMOVE", "EP_EQUIP",
    "EP_REWARD", "EP_TRIO", "EP_RANK_1", "EP_RANK_2", "EP_RANK_3",
    "EP_RANK_4", "EP_RANK_5", "EP_RANK_6", "EP_RANK_7", "EP_NEXT",
    "EP_SCENE", "EP_LIGHT", "EP_V0", "EP_V1", "EP_V2",
    "EP_V3", "EP_POSE", "EP_PLAY", "EP_FREEZE", "EP_HIDE",
    "EP_TURN", "EP_ZOOM", "EP_CARD", "EP_SHARE", "EP_SET",
    "EP_KEY0", "EP_KEY1", "EP_KEY2", "EP_KEY3", "EP_KEY4",
    "EP_KEY5", "EP_KEY6", "EP_KEY7", "EP_KEY8", "EP_RESET",
    "EP_DRAG", "EP_CONFLICT", "EP_ALPHA", "EP_TEST", "EP_APPLY",
    "EP_HINT", "EP_COMPARE", "EP_LOAD", "EP_KEEP", "EP_EMPTY",
    "EP_COOLDOWN", "EP_BUILDTIP", "EP_RESTORE", "EP_TARGET", "EP_PRACTICE",
    "EP_MOVE", "EP_PANEL", "EP_NO_SHARE", "EART_SKY", "EART_SHADOW",
    "EART_FX", "EART_ALLY", "EART_SIGHT", "EART_PART", "EART_WILD",
    "EART_AA", "EART_RAIN", "EART_STORM", "EART_MIST", "EART_GOLD",
    "EART_NIGHT", "EART_SUN", "EART_AMBER", "EART_PINK", "EART_TUNING",
    "EART_NOTE", "EART_SKIP", "DIR_ADVISE_CC", "DIR_ADVISE_DASH", "DIR_ADVISE_ESCAPE",
    "DIR_ADVISE_MAP", "DIR_ADVISE_SHOP", "DIR_AIM", "DIR_CAMERA", "DIR_CHOOSE",
    "DIR_COACH", "DIR_DASH", "DIR_DRILL", "DIR_EARLY", "DIR_FIGHT",
    "DIR_FOG", "DIR_HEAT", "DIR_HIDE", "DIR_HP", "DIR_INCOMPATIBLE",
    "DIR_LOOP", "DIR_NONE", "DIR_ORIGINAL", "DIR_OVERLAP", "DIR_PRIVATE",
    "DIR_REBUILD", "DIR_RETAKE", "DIR_RETRY", "DIR_REVIEW", "DIR_SCRUB",
    "DIR_SHOP", "DIR_SHOT", "DIR_STEP", "DIR_TRAIL", "DIR_TRY",
    "DIR_UNLOOP", "DIR_WAIT", "MT_TAB0", "MT_TAB1", "MT_TAB2",
    "MT_TAB3", "MT_TIER0", "MT_TIER1", "MT_TIER2", "MT_SUCCESS",
    "MT_AGAIN", "MT_YOUR_TURN", "MT_PAIR", "MT_HEAL", "MT_WARD",
    "MT_ARMOR", "MT_TAUNT", "MT_VEIL", "MT_HASTE", "MT_ROLL",
    "MT_DASH", "MT_NEAR", "MT_FIELD", "MT_AIM", "MT_LOCK",
    "MT_DAILY_DONE", "MT_DAILY_GOAL", "MT_DAYS", "MT_RULES", "MT_DEMO",
    "MT_BEST", "MT_ORDER", "MT_SPEED", "MT_NEXT", "MT_MATCHES",
    "MT_WINS", "MT_ALL", "MT_BADGE0", "MT_BADGE1", "MT_BADGE2",
    "MT_ROLE_TANK", "MT_ROLE_ASSASSIN", "MT_ROLE_MAGE", "MT_ROLE_SUPPORT", "MT_ROLE_MARKSMAN",
    "MT_ROLE_FIGHTER", "MT_BADGE4", "MT_BADGE5", "MT_BADGE6", "MT_BADGE7",
    "MT_BADGE8", "MT_BADGE9", "MT_BADGE10", "MT_BADGE11", "MT_LOCAL",
    "MT_EMPTY", "MT_FAVORITE", "MT_POSITION", "MT_PARTICIPATE", "MT_GOLD",
    "MT_DAMAGE", "MT_STRUCTURE", "MT_SUPPORT", "MT_CONTROL",
))

LOBBY_KEYS.update((
    "EP_NOW", "EP_PIN", "EP_UNPIN", "EP_UNDO", "EP_AIMTEST",
    "EP_MEDAL0", "EP_MEDAL1", "EP_MEDAL2", "EP_MEDAL3", "EP_MEDAL4",
    "EP_MEDAL5", "EP_MEDAL6", "EP_MEDAL7", "EP_MEDAL8", "EP_MEDAL9",
    "EP_MEDAL10", "EP_MEDAL11", "MT_TACTIC", "MT_SEPARATE", "MT_GOAL_RESCUE",
    "MT_GOAL_RETREAT", "MT_GOAL_PURSUIT", "MT_LOST", "MT_STYLE", "MT_STYLE_NOTE",
    "MT_OFFENSE", "MT_SURVIVE", "EART_POSE", "EART_WIN", "EART_RUN",
    "EART_WEATHER", "EART_CONTRAST",
))

# Frontier chronicles, including all twelve chapters and their epilogues.
LOBBY_KEYS.update((
    "EX_PLAY", "EX_TAB0", "EX_TAB1", "EX_TAB2", "EX_TAB3",
    "EX_MODE0", "EX_MODE1", "EX_MODE2", "EX_RULE0", "EX_RULE1",
    "EX_RULE2", "EX_RECORD", "EX_WAVE", "EX_RANK0", "EX_RANK1",
    "EX_RANK2", "EX_ENTER", "EX_TRADE", "EX_PHASE", "EX_N_granit",
    "EX_Q_granit", "EX_A_granit", "EX_B_granit", "EX_END_granit", "EX_N_asteria",
    "EX_Q_asteria", "EX_A_asteria", "EX_B_asteria", "EX_END_asteria", "EX_N_mgla",
    "EX_Q_mgla", "EX_A_mgla", "EX_B_mgla", "EX_END_mgla", "EX_N_ratibor",
    "EX_Q_ratibor", "EX_A_ratibor", "EX_B_ratibor", "EX_END_ratibor", "EX_N_iskra",
    "EX_Q_iskra", "EX_A_iskra", "EX_B_iskra", "EX_END_iskra", "EX_N_omela",
    "EX_Q_omela", "EX_A_omela", "EX_B_omela", "EX_END_omela", "EX_N_gorn",
    "EX_Q_gorn", "EX_A_gorn", "EX_B_gorn", "EX_END_gorn", "EX_N_lada",
    "EX_Q_lada", "EX_A_lada", "EX_B_lada", "EX_END_lada", "EX_N_strizh",
    "EX_Q_strizh", "EX_A_strizh", "EX_B_strizh", "EX_END_strizh", "EX_N_tikhon",
    "EX_Q_tikhon", "EX_A_tikhon", "EX_B_tikhon", "EX_END_tikhon", "EX_N_veya",
    "EX_Q_veya", "EX_A_veya", "EX_B_veya", "EX_END_veya", "EX_N_klin",
    "EX_Q_klin", "EX_A_klin", "EX_B_klin", "EX_END_klin", "EX_SINGLE",
    "EX_GLOBAL", "EX_TRAITS", "EX_DUEL", "EX_MORE", "EX_POWER",
    "EX_FLAT", "EX_PERCENT", "EX_WOUND", "EX_SHIELD", "EX_SPEED",
    "EX_CDR", "EX_RULE", "EX_CAP", "EX_RAW", "EX_IN_P",
    "EX_IN_M", "EX_COUNTER", "EX_OUT", "EX_SKILL0", "EX_SKILL1",
    "EX_SKILL2", "EX_BILL", "EX_SLOTS", "EX_DUMMY", "EP_iskra",
    "EP_ratibor", "EP_strizh", "EP_omela", "EP_gorn", "EP_lada",
    "EP_tikhon", "EP_veya", "EP_klin", "EART_HOLD", "EART_MODEL",
    "EART_TEST", "EART_TESTING", "EART_BODY", "EART_FACE", "EART_WEAPON",
    "EART_FRAME", "MT_TAB4", "MT_TAB5", "MT_FEATS", "MT_GHOST",
    "MT_GHOST_ON", "MT_GHOST_OFF", "MT_TRACK0", "MT_TRACK1", "MT_TRACK2",
    "MT_TRACK3", "MT_TRACK4", "MT_PATH0", "MT_PATH1", "MT_PATH2",
    "MT_PATH3", "MT_PATH4", "MT_SAME", "MT_GHOST_NOTE", "MT_RECORD",
    "MT_GHOST_FIRST", "MT_GHOST_ERROR", "MT_CENTER", "MT_WAIT", "MT_EVADE",
    "MT_SPAWN", "MT_EXHIBIT0", "MT_EXHIBIT1", "MT_EXHIBIT2", "MT_EXHIBIT3",
    "MT_EXHIBIT4", "MT_EXHIBIT5", "MT_EXHIBIT6", "MT_RANK1", "MT_RANK2",
    "MT_RANK3", "MT_RANK4", "MT_RANK5", "MT_RANK6", "MT_RANK7",
    "EP_MEDAL12", "EP_MEDAL13", "EP_MEDAL14", "EP_MEDAL15", "EP_MEDAL16",
    "EP_MEDAL17", "EP_MEDAL18", "EP_MEDAL19", "EP_MEDAL20", "EP_MEDAL21",
    "EP_MEDAL22", "EP_MEDAL23", "MT_FEAT0", "MT_FEAT1", "MT_FEAT2",
    "MT_FEAT3", "MT_FEAT4", "MT_FEAT5", "MT_FEAT6", "MT_FEAT7",
    "MT_FEAT8", "MT_FEAT9", "MT_FEAT10", "MT_FEAT11", "MT_NOWINS",
    "RV_ACT0", "RV_ACT1", "RV_ACT2", "RV_ACT3", "RV_ACT4",
    "RV_ACT5", "RV_ACT6", "RV_ADVISE_WAVE", "RV_ALIVE", "RV_ASSIST",
    "RV_AVG", "RV_BEST", "RV_BREAK", "RV_BURST", "RV_CC",
    "RV_DAMAGE", "RV_DEAD", "RV_FIGHTS", "RV_FINISH", "RV_FOLLOW",
    "RV_GUARD", "RV_LOOP", "RV_MULTI", "RV_NEAR", "RV_OPEN",
    "RV_PERSONAL", "RV_PLAY", "RV_POINT_A", "RV_POINT_B", "RV_QUIET",
    "RV_QUIET_KEY", "RV_RETREAT", "RV_SAVE", "RV_SHOW_MAP", "RV_SIGHT",
    "RV_WAVE", "RV_ZONES", "RV_ZONE_KEY", "RV_TITLE_asteria", "RV_TITLE_gorn",
    "RV_TITLE_granit", "RV_TITLE_iskra", "RV_TITLE_klin", "RV_TITLE_lada", "RV_TITLE_mgla",
    "RV_TITLE_omela", "RV_TITLE_ratibor", "RV_TITLE_strizh", "RV_TITLE_tikhon", "RV_TITLE_veya",
    "RV_TOWER", "RV_ADVISE_TOWER",
))

def validate_keyed_texts(path, expected_keys, description, placeholders=None):
    """Fail closed: every expected key exactly once, five nonempty locales."""
    with path.open(encoding="utf-8-sig", newline="") as stream:
        rows = list(csv.reader(stream))
    if (not rows or rows[0] != TEXT_HEADER
            or len(rows) != len(expected_keys) + 1
            or any(len(row) != 6 or not all(cell.strip() for cell in row) for row in rows)
            or {row[0] for row in rows[1:]} != expected_keys):
        raise ValueError(f"Invalid {description}: missing, duplicate or unrecognized key/locale")
    if placeholders is not None and any(
            t.count("{0}") != int(row[0] in placeholders)
            for row in rows[1:] for t in row[1:]):
        raise ValueError(f"Invalid {description} placeholders")


def validate_hero_profiles(roster, progression, trials):
    growth = progression["hero_growth"]
    if len(growth) != len(roster) or {row["id"] for row in growth} != set(roster):
        raise ValueError("Expected one growth profile per hero")
    for row in growth:
        for field in ("hp_per_level_frac", "attack_per_level_frac", "armor", "magic_resist",
                      "armor_per_level", "magic_resist_per_level"):
            value = row.get(field)
            if type(value) not in (int, float) or not math.isfinite(value) or value < 0:
                raise ValueError(f"Invalid {field} for {row['id']}")
        for stat in ("armor", "magic_resist"):
            if row[stat] + (progression["max_level"] - 1) * row[stat + "_per_level"] > 300:
                raise ValueError(f"Defense exceeds combat limit for {row['id']}")
    if len(trials) != len(roster) or {row["id"] for row in trials} != set(roster):
        raise ValueError("Expected one training report per hero")
    for hero in trials:
        skills = hero["skills"]
        totals = ("success", "attempts", "controlTicks", "slowTicks")
        counts = ("angleSuccess", "positionSuccess", "timingSuccess")
        if [s["slot"] for s in skills] != [1, 2, 3]:
            raise ValueError(f"Invalid training slots for {hero['id']}")
        for skill in skills:
            if (any(type(skill[k]) is not int or skill[k] < 0 for k in totals + counts)
                    or skill["attempts"] != 48 or any(skill[k] > 16 for k in counts)
                    or skill["success"] != sum(skill[k] for k in counts)):
                raise ValueError(f"Invalid trial count for {hero['id']}")
            for key in ("damage", "heal", "shield", "distance", "haste"):
                value = skill[key]
                if type(value) not in (int, float) or not math.isfinite(value) or value < 0:
                    raise ValueError(f"Invalid {key} for {hero['id']}")
        if any(type(hero[k]) is not int or hero[k] != sum(s[k] for s in skills) for k in totals):
            raise ValueError(f"Invalid training results for {hero['id']}")


def source_files(repo):
    balance = repo / "data/balance"
    bot = json.loads((balance / "bot.json").read_text(encoding="utf-8"))
    for key, schema in (("self_play", 1), ("self_play_combat", 2), ("self_play_trial_2000", 2)):
        if key not in bot:
            continue
        policy = bot[key]
        if (not isinstance(policy, dict) or set(policy) != {"schema", "weights"} or
                type(policy["schema"]) is not int or policy["schema"] != schema or
                not isinstance(policy["weights"], list) or len(policy["weights"]) != 32 * schema or
                not all(type(v) in (float, int) and -3 <= v <= 3 for v in policy["weights"])):
            raise ValueError(f"Invalid self-play policy {key}")
        if schema == 2 and policy["weights"][:32] != bot.get("self_play", {}).get("weights"):
            raise ValueError("Combat policy must preserve the bundled tactical weights")
    roster = json.loads((balance / "heroes.json").read_text(encoding="utf-8"))["order"]
    if len(roster) != len(set(roster)) or any(not name.isascii() or not name.isalnum() for name in roster):
        raise ValueError("Malformed hero roster")
    translations = repo / "data/translations/texts.csv"
    with translations.open(encoding="utf-8-sig", newline="") as stream:
        table = csv.reader(stream)
        if next(table) != ["keys", "ru", "en", "id", "tl", "zh_CN"]:
            raise ValueError("Translations do not cover the expected five locales")
    guardian_text = repo / "ports/unity/Art/Map/guardian_objectives.csv"
    validate_keyed_texts(guardian_text, OBJECTIVE_KEYS, "objective texts", OBJECTIVE_PLACEHOLDERS)
    prologue = repo / "prototypes/ratibor_sandbox/i18n/prologue.csv"
    with prologue.open(encoding="utf-8-sig", newline="") as stream:
        lines = list(csv.reader(stream))
    if (len(lines) != 13 or lines[0] != ["keys", "ru", "en", "id", "tl", "zh_CN"]
            or len({row[0] for row in lines if row}) != 13
            or any(len(row) != 6 or not all(row) for row in lines)):
        raise ValueError("Invalid original prologue texts")
    lobby = repo / "ports/unity/Art/Map/lobby.csv"
    hint_keys = {
        "UNITY_HINT_" + skill["name_key"]
        for name in roster
        for skill in json.loads((balance / f"hero_{name}.json").read_text(encoding="utf-8"))["skills"]
    }
    if hint_keys != HINT_KEYS or len(hint_keys) != 3 * len(roster):
        raise ValueError("Expected three distinct skill hints per hero")
    validate_keyed_texts(lobby, LOBBY_KEYS, "lobby/update/position/skill translations")
    trials = repo / "ports/unity/skill-lab/results.json"
    validate_hero_profiles(roster, json.loads((balance / "progression.json").read_text(encoding="utf-8")),
                           json.loads(trials.read_text(encoding="utf-8"))["heroes"])
    inputs = list(balance.glob("*.json")) + [translations, guardian_text, prologue, lobby, trials]
    for name in roster:
        model = repo / "assets/hero_models" / name
        inputs.extend((balance / f"hero_{name}.json", model / f"{name}.glb", model / "LICENSE.md"))
    hero_art = repo / "ports/unity/Art/Heroes"
    inputs.extend(hero_art / name / (name + ".glb") for name in ("ratibor", "iskra", "granit", "strizh"))
    inputs.append(hero_art / "PROVENANCE.md")
    creep_art = repo / "ports/unity/Art/Creeps"
    inputs.extend(creep_art / name for name in ("creep_blue.glb", "creep_red.glb", "PROVENANCE.md"))
    map_art = repo / "prototypes/ratibor_sandbox/assets/rubezh_v2"
    for name in ("terrain", "core_blue", "core_red", "tower_blue", "tower_red",
                 "healing_stone", "speed_stone", "guardian_sculpt", "neutral_green", "neutral_cyan"):
        inputs.append(map_art / (name + ".glb"))
    snapshot = json.loads((repo / WOODLAND).read_text(encoding="utf-8"))
    for source, checksum in snapshot["sources"].items():
        if hashlib.sha256((repo / source).read_bytes()).hexdigest() != checksum:
            raise ValueError(f"Stale woodland snapshot: {source}; regenerate from Godot")
    assets = {batch["asset"] for batch in snapshot["batches"]}
    if any(not name.replace("_", "").isalnum() for name in assets):
        raise ValueError("Malformed woodland mesh name")
    inputs += [repo / WOODLAND, repo / CREDITS]
    inputs.append(repo / "ports/unity/Art/Map/Court/guardian_court_resonance.glb")
    architecture = repo / "ports/unity/Art/Map/Architecture"
    inputs += [architecture / name for name in ("tower_blue.glb", "tower_red.glb", "core_blue.glb", "core_red.glb", "bastion_blue.glb", "bastion_red.glb",
                 "shrine_purple.glb", "shrine_orange.glb", "architecture.json", "PROVENANCE.md")]
    foliage = repo / "ports/unity/Art/Map/Foliage"
    inputs += [foliage / name for name in ("arena_brush_wood.glb", "arena_brush_leaf.glb", "arena_oak_wood.glb",
                 "arena_oak_leaf.glb", "arena_amber_wood.glb", "arena_amber_leaf.glb", "foliage.json", "PROVENANCE.md",
                 "arena_jacaranda_mobile.glb", "JACARANDA_LICENSE.md",
                 "jacaranda_leaves_albedo.png", "jacaranda_leaves_normal.png", "jacaranda_leaves_orm.png", "jacaranda_trunk_albedo.png", "jacaranda_trunk_normal.png", "jacaranda_trunk_orm.png", "jacaranda_branches_albedo.png", "jacaranda_branches_normal.png", "jacaranda_branches_orm.png",
                 "arena_understory_a.glb", "arena_understory_b.glb", "understory_albedo.png", "understory_normal.png", "understory_orm.png", "UNDERSTORY_LICENSE.md")]
    inputs += [foliage / name for name in ("arena_floor_fern_a.glb", "arena_floor_fern_b.glb",
                 "arena_floor_grass_a.glb", "arena_floor_grass_b.glb", "floor_provenance.json", "FLOOR_LICENSE.md")]
    rocks = repo / "ports/unity/Art/Map/Rocks"
    inputs += [rocks / (f"arena_moss_rock_{i:02d}.glb") for i in range(1,7)]
    inputs += [rocks / "arena_cliff_01.glb", rocks / "LICENSE.md", rocks / "rock_provenance.json"]
    inputs += [rocks / (kind + "_" + channel + ".png") for kind in ("moss_rock", "cliff")
               for channel in ("albedo", "normal", "orm")]
    inputs += [rocks / (kind + "_" + channel + ".png") for kind in ("natural_grass", "natural_lichen")
               for channel in ("base", "normal", "orm")]
    inputs.append(rocks / "surface_provenance.json")
    fort = repo / "ports/unity/Art/Map/Fort"
    inputs += [fort / name for name in ("arena_fort_round.glb", "arena_fort_gate.glb", "arena_fort_wall.glb", "fort_provenance.json", "fort_original_files.json", "LICENSE.md")]
    inputs += [fort / ("fort_" + kind + "_" + channel + ".png") for kind in ("wall", "trim")
               for channel in ("albedo", "normal", "orm")]
    creatures = repo / "ports/unity/Art/Map/Creatures"
    inputs += [creatures / name for name in ("camp_purple.glb", "camp_orange.glb", "camp_small.glb", "camp_special.glb",
                 "turtle.glb", "lord_blue.glb", "lord_red.glb", "creatures.json", "PROVENANCE.md")]
    inputs.append(repo / ARENA_THREE)
    realistic = repo / "ports/unity/Art/Map/RealisticPBR"
    inputs += [realistic / (name + "_" + channel + ".png")
               for name in ("real_forest", "real_paving", "real_trail")
               for channel in ("base", "normal", "orm")]
    inputs += [realistic / "LICENSE.md", realistic / "terrain_provenance.json"]
    inputs += [repo / path for path in TEXTURE_CONVERSIONS]
    inputs += [repo / (SURFACES + name + ".png") for name in ORIGINAL_PNG]
    details = Path(CREDITS).parent
    inputs += [repo / details / (prop + ".glb") for prop in (*COURT_PROPS, *DRESSING_PROPS)]
    inputs += [repo / details / "WISPMERE_LICENSE.txt", repo / DRESSING_SOURCE]
    verify_river_sources(repo)
    inputs += [repo / WOODLAND_ROOT / (asset + ".glb") for asset in assets]
    audio_dir = repo / "ports/unity/Art/Audio"
    audio_manifest_path = audio_dir / "combat-bank-sha256.json"
    audio_manifest = json.loads(audio_manifest_path.read_text(encoding="utf-8"))
    audio_cfg = json.loads((balance / "combat_audio.json").read_text(encoding="utf-8"))
    audio_keys = set(audio_cfg["cues"]) | {f"{hero}_skill_{slot + 1}"
        for hero in audio_cfg["hero_notes"] for slot in range(len(audio_cfg["skills"]))}
    audio_files = {p.name: p for p in audio_dir.glob("*.wav")}
    if set(audio_files) != set(audio_manifest) or set(audio_files) != {key + ".wav" for key in audio_keys}:
        raise ValueError("Original combat WAV bank and cue table differ")
    for name, wav in audio_files.items():
        if hashlib.sha256(wav.read_bytes()).hexdigest() != audio_manifest[name]["sha256"]:
            raise ValueError(f"Original combat audio changed: {name}")
    inputs.extend(audio_files.values())
    ambience=repo/"ports/unity/Art/Map/EnvironmentAudio"
    ambient_manifest=ambience/"environment-audio.json"
    ambient_rows=json.loads(ambient_manifest.read_text(encoding="utf-8"))
    expected={"arena_wind.wav","arena_leaves.wav","camp_windup.wav","camp_strike.wav","turtle_windup.wav","turtle_strike.wav","tower_impact.wav","tower_rubble.wav"}
    if {r["file"] for r in ambient_rows}!=expected or {f.name for f in ambience.glob("*.wav")}!=expected:
        raise ValueError("Arena environmental audio differs from manifest")
    for row in ambient_rows:
        wav=ambience/row["file"]
        if hashlib.sha256(wav.read_bytes()).hexdigest()!=row["sha256"]:raise ValueError("Environment WAV hash mismatch")
        inputs.append(wav)
    inputs.extend((ambient_manifest,ambience/"PROVENANCE.md"))
    return sorted(set(inputs))

def lossless_webp_to_png(data):
    # Unity imports PNG; copy the original decoded RGBA pixels without reducing resolution.
    library = ctypes.util.find_library("webp")
    if not library:
        raise RuntimeError("The Unity art stage needs system libwebp (Ubuntu package: libwebp7)")
    webp = ctypes.CDLL(library)
    webp.WebPDecodeRGBA.argtypes = [ctypes.c_char_p, ctypes.c_size_t, ctypes.POINTER(ctypes.c_int), ctypes.POINTER(ctypes.c_int)]
    webp.WebPDecodeRGBA.restype = ctypes.c_void_p
    webp.WebPFree.argtypes = [ctypes.c_void_p]
    webp.WebPFree.restype = None
    width, height = ctypes.c_int(), ctypes.c_int()
    buf = webp.WebPDecodeRGBA(data, len(data), ctypes.byref(width), ctypes.byref(height))
    if not buf:
        raise ValueError("Cannot decode original map texture")
    try:
        if not (1 <= width.value <= 4096 and 1 <= height.value <= 4096):
            raise ValueError("Unexpected map texture dimensions")
        stride = width.value * 4
        pixels = ctypes.string_at(buf, stride * height.value)
        rows = b"".join(b"\x00" + pixels[i:i + stride] for i in range(0, len(pixels), stride))
    finally:
        webp.WebPFree(buf)
    def chunk(tag, b):
        return struct.pack(">I", len(b)) + tag + b + struct.pack(">I", zlib.crc32(tag + b))
    return (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", width.value, height.value, 8, 6, 0, 0, 0))
            + chunk(b"IDAT", zlib.compress(rows, 9)) + chunk(b"IEND", b""))


COURT_PROPS = ("ruin_obelisk_rune", "ruin_arch_broken", "ruin_column_broken")
COURT_FOLDER = "prototypes/ratibor_sandbox/assets/free_map_art/"
COURT_OUTPUT = "ports/unity/Art/Map/Court/"


def court_textures(glb):
    """Extract original PNG payloads, without decoding or changing source pixels."""
    magic, version, length = struct.unpack_from("<4sII", glb)
    json_len, json_tag = struct.unpack_from("<I4s", glb, 12)
    if magic != b"glTF" or version != 2 or length != len(glb) or json_tag != b"JSON":
        raise ValueError("Invalid Court GLB header")
    doc = json.loads(glb[20:20 + json_len])
    bin_len, bin_tag = struct.unpack_from("<I4s", glb, 20 + json_len)
    if bin_tag != b"BIN\0" or bin_len + 28 + json_len != len(glb):
        raise ValueError("Invalid Court GLB binary chunk")
    material = next(m for m in doc["materials"] if m["name"] == "Wispmere_Palette")
    pbr = material["pbrMetallicRoughness"]
    result = {}
    for key, texture in (("Albedo", pbr["baseColorTexture"]), ("ORM", pbr["metallicRoughnessTexture"]),
                         ("Emission", material["emissiveTexture"])):
        image = doc["images"][doc["textures"][texture["index"]]["source"]]
        view = doc["bufferViews"][image["bufferView"]]
        offset, size = view.get("byteOffset", 0), view["byteLength"]
        if image["mimeType"] != "image/png" or view["buffer"] != 0 or not (0 <= offset < offset + size <= bin_len):
            raise ValueError("Invalid Court palette texture")
        data = glb[28 + json_len + offset:28 + json_len + offset + size]
        if not data.startswith(b"\x89PNG\r\n\x1a\n"):
            raise ValueError("Court palette isn't an embedded PNG")
        result[key] = data
    return result


def expected(repo):
    files = {}
    manifest = []
    for path in source_files(repo):
        key = path.relative_to(repo).as_posix()
        data = path.read_bytes()
        files[key] = data
        manifest.append({"path": key, "bytes": len(data), "sha256": hashlib.sha256(data).hexdigest()})
    generated = []
    for source, target in TEXTURE_CONVERSIONS.items():
        data = lossless_webp_to_png(files[source])
        if source in PBR_CONVERSIONS and struct.unpack_from(">II", data, 16) != (1024, 1024):
            raise ValueError(f"Unexpected CC0 PBR texture dimensions: {source}")
        files[target] = data
        generated.append({"path": target, "source": source, "sha256": hashlib.sha256(data).hexdigest()})
    sources = [COURT_FOLDER + prop + ".glb" for prop in (*COURT_PROPS, *DRESSING_PROPS)]
    court = court_textures(files[sources[0]])
    if any(court_textures(files[source]) != court for source in sources[1:]):
        raise ValueError("FreeMapArt prop images no longer share one palette")
    for name, data in court.items():
        target = COURT_OUTPUT + name + ".png"
        files[target] = data
        generated.append({"path": target, "sources": sources, "sha256": hashlib.sha256(data).hexdigest()})
    data = dressing_layout(files[DRESSING_SOURCE])
    files[DRESSING_LAYOUT] = data
    generated.append({"path": DRESSING_LAYOUT, "source": DRESSING_SOURCE,
                      "sha256": hashlib.sha256(data).hexdigest()})
    # JsonUtility cannot read nested scalar arrays: rewrap coordinates without changing
    # either checked-in source or any numeric value.
    map_file, river_file = "data/balance/map.json", "data/balance/river_spirit.json"
    camp = json.loads(files[map_file])["side_camps"]
    spirit = json.loads(files[river_file])
    def point(pair):
        if len(pair) != 2 or not all(type(x) in (int, float) for x in pair):
            raise ValueError(f"Bad neutral objective position: {pair}")
        return {"x": pair[0], "y": pair[1]}
    layout = {
        "river": spirit,
        "river_sites": [point(pair) for pair in spirit["sites"]],
        "camp": camp,
        "camp_sites": [{"center": point(site["center"]), "members": [point(m) for m in site["members"]],
                         "haste": site["reward"] == "haste"} for site in camp["sites"]],
    }
    # Keep only Unity-readable fields inside the balance objects.
    del layout["river"]["sites"], layout["camp"]["sites"]
    data = (json.dumps(layout, ensure_ascii=False, indent=2, allow_nan=False) + "\n").encode()
    files[NEUTRAL_LAYOUT] = data
    generated.append({"path": NEUTRAL_LAYOUT, "sources": [map_file, river_file], "sha256": hashlib.sha256(data).hexdigest()})
    map_data = json.loads(files[map_file])
    minimap = {"trails": [{"points": [point(p) for p in trail["points"]]}
                          for trail in map_data["side_paths"]]}
    files[MINIMAP_LAYOUT] = (json.dumps(minimap, indent=2, allow_nan=False) + "\n").encode()
    generated.append({"path": MINIMAP_LAYOUT, "source": map_file, "sha256": hashlib.sha256(files[MINIMAP_LAYOUT]).hexdigest()})
    three = json.loads(files[ARENA_THREE])
    if three["layout_version"] not in (3, 4) or len(three["routes"]) != 3:
        raise ValueError("Invalid new three-lane layout")
    three_map = {"trails": [{"points": r["points"], "width": r["width"], "is_lane": True} for r in three["routes"]] +
                 [{"points": [point(p) for p in t["points"]], "width": t["width"], "is_lane": False} for t in three["side_paths"]],
                 "brushes": [{"center": point(b["pos"]), "rx": b["radii"][0], "ry": b["radii"][1]} for b in three["brushes"]],
                 "obstacles": [{"center": point(o["pos"]), "rx": o["radius"], "ry": o["radius"]} for o in three["obstacles"]]}
    tc = dict(three["side_camps"])
    three_neutral = {"river": layout["river"],
                     "river_sites": [point(p) for p in three["spirit_sites"]],
                     "camp": tc,
                     "camp_sites": [{"center": point(c["center"]), "members": [point(p) for p in c["members"]],
                                     "haste": c["reward"] == "haste", "minor": c["reward"] == "minor", "reward": c["reward"]} for c in tc.pop("sites")]}
    for path, obj in ((THREE_MINIMAP, three_map), (THREE_NEUTRALS, three_neutral)):
        files[path] = (json.dumps(obj, indent=2, allow_nan=False) + "\n").encode()
        generated.append({"path": path, "sources": [ARENA_THREE, river_file], "sha256": hashlib.sha256(files[path]).hexdigest()})
    source = "data/balance/upgrades.json"
    files[UPGRADE_LAYOUT] = adapt_upgrades(json.loads(files[source]))
    generated.append({"path": UPGRADE_LAYOUT, "source": source, "sha256": hashlib.sha256(files[UPGRADE_LAYOUT]).hexdigest()})
    files["manifest.json"] = (json.dumps({"files": manifest, "generated": generated}, ensure_ascii=False, indent=2) + "\n").encode()
    return files

def stage(files, out, check):
    if check:
        missing = [key for key, data in files.items() if not (out / key).is_file()
                   or (out / key).read_bytes() != data]
        extras = [str(file.relative_to(out)) for file in out.rglob("*")
                  if file.is_file() and file.suffix != ".meta" and file.relative_to(out).as_posix() not in files]
        if missing or extras:
            raise ValueError(f"Staged content differs: missing/changed={missing}, extra={extras}")
        return
    for key, data in files.items():
        dest = out / key
        dest.parent.mkdir(parents=True, exist_ok=True)
        if dest.is_file() and dest.read_bytes() == data:
            continue
        with tempfile.NamedTemporaryFile(dir=dest.parent, delete=False) as tmp:
            tmp.write(data)
            pending = Path(tmp.name)
        pending.replace(dest)
    stage(files, out, True)

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--check", action="store_true", help="compare staged files with the source")
    args = parser.parse_args()
    # Editor-only compilation omits the Android branch; prevent a player
    # build from discovering a missing built-in JNI package late in CI.
    modules = json.loads((PORT / "Packages" / "manifest.json").read_text())["dependencies"]
    if modules.get("com.unity.modules.androidjni") != "1.0.0":
        raise RuntimeError("Arena Android updater requires com.unity.modules.androidjni")
    if modules.get("com.unity.modules.imageconversion") != "1.0.0":
        raise RuntimeError("Arena embedded PNG/JPEG textures require com.unity.modules.imageconversion")
    files = expected(REPO)
    stage(files, OUT, args.check)
    print(f"PASS: {len(files) - len(TEXTURE_CONVERSIONS) - 8} staged sources + {len(TEXTURE_CONVERSIONS)} lossless PNGs + 3 original shared palette textures + dressing, neutral, upgrade and minimap layouts + SHA-256 manifest")

if __name__ == "__main__":
    main()
