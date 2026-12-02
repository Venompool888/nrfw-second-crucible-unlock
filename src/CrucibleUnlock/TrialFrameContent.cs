using System;
using Il2CppQuantum;

namespace CrucibleUnlock
{
    // T-043: reads the private trial content from the Frame passed to a simulation
    // callback into plain managed values for TrialFrameReadinessPolicy. Only values
    // (GUIDs, enums, flags, strings) leave this class; no native object identity is
    // read, compared or cached, and nothing is written.
    internal static class TrialFrameContent
    {
        internal static TrialPlaylistContent ReadPlaylist(AssetObject asset)
        {
            if (asset == null) return null;
            var p = asset.TryCast<InfiniteDungeonPlaylist>();
            if (p == null) return new TrialPlaylistContent { IsPlaylist = false, Guid = asset.Guid.Value };
            var content = new TrialPlaylistContent
            {
                Guid = p.Guid.Value,
                Path = p.Path,
                PlaylistType = (int)p.PlaylistType,
                SpawnPoint = p.SpawnPoint.Id.Value,
                DisableLootDrops = p.DisableLootDrops,
                DisableHealingItemsUsage = p.DisableHealingItemsUsage,
                DisableExperienceGain = p.DisableExperienceGain,
                RespiteX = p.RespiteRoomRange.X,
                RespiteY = p.RespiteRoomRange.Y
            };
            var entries = p.Entries;
            if (entries == null) return content;
            int count = entries.Count;
            content.Entries = new TrialPlaylistEntryContent[count];
            for (int i = 0; i < count; ++i)
            {
                var entry = entries[i];
                if (entry == null) continue;
                var nuggets = entry.Nuggets;
                long[] ids = null;
                if (nuggets != null)
                {
                    ids = new long[nuggets.Length];
                    for (int j = 0; j < ids.Length; ++j) ids[j] = nuggets[j].Id.Value;
                }
                content.Entries[i] = new TrialPlaylistEntryContent
                {
                    RandomizedFromType = entry.RandomizedFromType,
                    FloorType = (int)entry.FloorType,
                    SpecificFloor = entry.SpecificFloor.Id.Value,
                    Nuggets = ids
                };
            }
            return content;
        }

        // Static assets resolve through the Frame's asset resolution (ResourceManager),
        // which holds the same build data on every peer. Returns the first missing GUID, or 0.
        internal static long FirstMissingDependency(Frame frame, TrialDependency[] dependencies)
        {
            if (dependencies == null) return 0;
            foreach (var dependency in dependencies)
            {
                var asset = frame.Context.ResourceManager.GetAsset(new AssetGuid { Value = dependency.Guid });
                bool present = asset != null && dependency.Kind switch
                {
                    TrialDependencyKind.Floor => asset.TryCast<InfiniteDungeonFloorData>() != null,
                    TrialDependencyKind.Nugget => asset.TryCast<NuggetData>() != null,
                    _ => asset.TryCast<WorldSpawnPointData>() != null
                };
                if (!present) return dependency.Guid;
            }
            return 0;
        }

        // One restored profile as the CURRENT Frame sees it. The NPC and controller
        // assets are passed in (the Frame's dynamic copies, or serializer copies in the
        // OnInit self-test); storage entries are resolved through the Frame by GUID.
        internal static TrialNpcContent ReadNpc(Frame frame, EnemyRestorationProfile profile,
            AssetObject npcAsset, AssetObject controllerAsset)
        {
            var content = new TrialNpcContent();
            var npc = npcAsset?.TryCast<NpcData>();
            if (npc != null)
            {
                content.NpcPresent = true;
                content.NpcGuid = npc.Guid.Value;
                content.NpcPath = npc.Path;
                content.Host = npc.EntityDataAssetRef.Id.Value;
                content.Controller = npc.ControllerDataAssetRef.Id.Value;
                content.Team = npc.TeamData.Id.Value;
            }
            // Native InstanceDataStorageSystem.Resolve throws InstanceDataLookupException
            // for an unknown id, so test the GUID lookup first: missing is content, not an error.
            var storage = frame.InstanceDataStorage;
            if (storage != null && storage.m_storageNpcData.m_lookup.ContainsKey(profile.NpcGuid))
            {
                var stored = storage.Resolve(new NpcDataId { InternalId = profile.NpcGuid }).Get(frame);
                if (stored != null)
                {
                    content.StorageNpcGuid = stored.Guid.Value;
                    content.StorageNpcPath = stored.Path;
                }
            }
            if (storage != null && storage.m_storageRuntimeNpcAttachments.m_lookup.ContainsKey(profile.NpcGuid))
            {
                var block = storage.Resolve(new RuntimeNpcAttachmentsId { InternalId = profile.NpcGuid }).Get(frame);
                if (block != null)
                {
                    content.BlockId = block.Id;
                    var blockNpc = block.NpcData.Get(frame);
                    content.BlockNpcGuid = blockNpc != null ? blockNpc.Guid.Value : 0;
                }
            }
            var controller = controllerAsset?.TryCast<ControllerData>();
            if (controller != null)
            {
                content.ControllerPresent = true;
                content.ControllerGuid = controller.Guid.Value;
                content.ControllerPath = controller.Path;
                // Native ControllerData.GetTreeRef resolves the storage tree by this
                // asset's GUID, so a rebuilt copy finds the same tree.
                if (storage != null && storage.m_storageTree.m_lookup.ContainsKey(content.ControllerGuid))
                {
                    var tree = controller.GetTreeRef(frame).Get(frame);
                    content.TreeOwnerGuid = tree != null ? tree.OwnerGuid.Value : 0;
                }
            }
            return content;
        }

        // The game's own asset serializer, the same one DynamicAssetDB uses for Frame
        // snapshots. Used only by the OnInit online-copy self-test.
        internal static AssetObject RoundTrip(Frame frame, AssetObject asset)
        {
            if (asset == null) throw new InvalidOperationException("Online-copy self-test asset is missing.");
            var serializer = frame.Context.AssetSerializer;
            var copies = IAssetSerializerExtensions.AssetsFromByteArray(serializer,
                IAssetSerializerExtensions.AssetToByteArray(serializer, asset));
            if (copies == null || copies.Length != 1 || copies[0] == null)
                throw new InvalidOperationException("Asset serializer round trip did not return one copy: " + asset.Guid.Value);
            return copies[0];
        }
    }
}
