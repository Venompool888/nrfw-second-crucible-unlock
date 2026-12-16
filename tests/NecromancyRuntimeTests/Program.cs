using System;
using System.Collections.Generic;
using Il2CppQuantum;
using Necromancy;

const long stripped = 1517195206467649175, guid = 3356984145834573191;
int n = 0;
void Check(bool ok, string name) { if (!ok) throw new Exception(name); Console.WriteLine("PASS: " + name); ++n; }
var frame = new Frame(); var assets = frame.Context.ResourceManager; var slot = frame.InstanceDataStorage.m_storageEntityData;
var rule = new object(); var rules = new ConfiguredActions(); var logs = new List<string>();
bool Accept(long[] ids = null, long pose = 0) => rules.Resolve(frame, rule, "probe", ids ?? new[]{guid}, pose, logs.Add, out _) != null;
var good = new ActionData(); var bad = new ActionData(); bad.TimelineData.SpawnEntityEvents.Add(new Spawn(stripped));
assets[guid] = bad; assets[1] = good;
for (int i = 0; i < 1800; i++) if (Accept(new[]{1L, guid})) throw new Exception("bad cycle admitted");
Check(logs.Count == 1 && logs[0].Contains("SpawnEntity target=" + stripped) && assets.Reads == 2, "whole gesture cycle rejected before first choice; one log in 1800 frames");
rules.Clear(); Check(!Accept(new[]{1L}, guid), "bad player pose rejects whole entrance");
rules.Clear(); Check(!Accept(new[]{1L,guid}), "bad second entrance step rejects sequence");
var target = new ProjectileData { Guid = new AssetGuid { Value = stripped } }; assets[stripped] = target;
rules.Clear(); Check(!Accept(), "resource alone is insufficient");
slot.m_lookup[stripped] = 1; slot.m_storage.Add(target);
rules.Clear(); Check(Accept(), "second session same IDs now present");
assets.Remove(stripped); Check(!Accept(), "target removed since earlier command");
assets[stripped] = target; rules.Clear(); slot.m_lookup[stripped] = 2; Check(!Accept(), "invalid one-based slot");
slot.m_lookup[stripped] = 1; slot.m_storage[0] = new EntityData { Guid = target.Guid }; rules.Clear(); Check(!Accept(), "foreign row");
slot.m_storage[0] = target;
var state = new TimelineActionData(); state.ProjectileEvents.Add(new Shot(88)); good.States.Add(state); assets[guid] = good;
rules.Clear(); Check(!Accept(), "state projectile override missing");
var pair = new PairedActionData(); pair.Baked.AttackerAlternateEndingsData = new[]{new Actor {TimelineData = state}}; assets[guid] = pair;
rules.Clear(); Check(!Accept(), "paired alternate ending missing projectile");
foreach (var subtype in new ActionData[]{new RangedAttackData{ProjectileData=88},new PhaseTransitioningProjectileAttackData{ProjectileData=88},new GrenadeThrowActionData{ProjectileData=88},new BowAttackData{OverrideProjectile=88},new BowMultishotAttackData{OverrideProjectile=88}})
{ assets[guid] = subtype; rules.Clear(); Check(!Accept(), subtype.GetType().Name + " missing projectile"); }
var bow = new BowAttackData { OverrideProjectile = stripped }; assets[guid] = bow; rules.Clear(); Check(Accept(), "valid typed shot");
assets[stripped] = slot.m_storage[0] = new EntityData { Guid = target.Guid }; Check(!Accept(), "non-projectile entity rejected for shot");
bow.OverrideProjectile = 0; rules.Clear(); Check(Accept(), "unset optional override");
bow.OverrideProjectile = -2; target.Guid.Value = -2; slot.m_lookup[-2] = 1; slot.m_storage[0] = target; frame.DynamicAssetDB[-2] = target;
Check(Accept(), "dynamic target present in both stores");
rules.Clear(); assets.Fault = true; int reads = assets.Reads, before = logs.Count;
for (int i = 0; i < 1800; i++) if (Accept()) throw new Exception("getter escaped");
Check(logs.Count == before+1 && assets.Reads == reads+1, "getter fault isolated in 1800 frames");
rules.Clear(); assets.Fault = false; assets[guid] = good = new ActionData();
good.TimelineData.WeaponColliders.Add(new(9,false));
Check(!Accept(), "required collider missing");
var set = new WeaponColliderData(); set.Keys.Add(9); assets[17] = set;
assets[18] = new NpcEntityData { ColliderData = 17 }; assets[19] = new NpcData { EntityDataAssetRef = 18 };
Check(rules.Resolve(frame,rule,"probe",new[]{guid},0,logs.Add,out _,19) != null, "same rule on compatible receiver");
rules.Clear(); good.TimelineData.WeaponColliders[0] = new(9,true); Check(Accept(), "optional collider absent");
NecromancyMod.Simulate(Check);
Console.WriteLine($"{n}/{n} runtime scenarios passed");
