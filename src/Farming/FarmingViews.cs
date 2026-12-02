using System;
using System.Collections.Generic;
using Il2Cpp;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.Forsaken;
using Il2CppQuantum;
using UnityEngine;
using UnityMesh = UnityEngine.Mesh;
using UnityObject = UnityEngine.Object;

namespace Farming
{
    public sealed partial class FarmingMod
    {
        private sealed class PlotVisualInstance
        {
            internal SpawnedPlotRecord Record;
            internal GameObject Root;
            internal UnityMesh SharedQuadMesh;
            internal Material UntilledMat;
            internal Material DryTilledMat;
            internal Material WetTilledMat;
            internal MeshRenderer[] TileRenderers;
            internal FarmableTileState[] ObservedStates;
            internal bool[] ObservedWet;
            internal long[] ObservedCropGuids;
            internal FarmableCropView[] CropViews;
        }

        private static readonly List<PlotVisualInstance> ActivePlotViews = new();

        private static void RetirePlotViews()
        {
            while (PendingPlotViews.TryDequeue(out _)) { }
            foreach (var v in ActivePlotViews)
            {
                try
                {
                    if (v.Root != null) UnityObject.Destroy(v.Root);
                    if (v.SharedQuadMesh != null) UnityObject.Destroy(v.SharedQuadMesh);
                    if (v.UntilledMat != null) UnityObject.Destroy(v.UntilledMat);
                    if (v.DryTilledMat != null) UnityObject.Destroy(v.DryTilledMat);
                    if (v.WetTilledMat != null) UnityObject.Destroy(v.WetTilledMat);
                }
                catch { }
            }
            ActivePlotViews.Clear();
        }

        private static void PumpPlotViews()
        {
            try
            {
                while (PendingPlotViews.TryDequeue(out var notice))
                {
                    if (notice?.Record != null)
                        CreatePlotVisual(notice.Record);
                }

                if (ActivePlotViews.Count == 0) return;
                var ctx = _toolViewContext ?? Il2CppMoon.Forsaken.Core.AssetCtx?.TryCast<RuntimeAssetResolutionContext>();
                for (int i = 0; i < ActivePlotViews.Count; ++i)
                    UpdatePlotVisual(ActivePlotViews[i], ctx);
            }
            catch (Exception e) { Error("pump-plot-views", e); }
        }

        private static void CreatePlotVisual(SpawnedPlotRecord rec)
        {
            var root = new GameObject("NRFWFarmPlotView_" + rec.InstanceGuid);
            root.transform.position = new Vector3(rec.CenterX, rec.CenterY + 0.03f, rec.CenterZ);
            root.transform.rotation = Quaternion.Euler(0f, rec.YawRadians * (180f / MathF.PI), 0f);
            UnityObject.DontDestroyOnLoad(root);

            float tileHalf = (float)(FarmingPolicy.DefaultPatchSize * 0.44);
            var quad = BuildHorizontalQuadMesh(tileHalf);
            var shader = FindSoilShader();
            var untilled = CreateSoilMaterial(shader, new Color(0.45f, 0.36f, 0.25f, 0.55f));
            var dryTilled = CreateSoilMaterial(shader, new Color(0.32f, 0.20f, 0.11f, 0.95f));
            var wetTilled = CreateSoilMaterial(shader, new Color(0.16f, 0.09f, 0.05f, 0.98f));

            int count = rec.Offsets.Length;
            var renderers = new MeshRenderer[count];
            for (int i = 0; i < count; ++i)
            {
                var tileGo = new GameObject("Tile_" + i);
                tileGo.transform.parent = root.transform;
                tileGo.transform.localPosition = new Vector3((float)rec.Offsets[i].X, 0f, (float)rec.Offsets[i].Z);
                tileGo.transform.localRotation = Quaternion.identity;
                tileGo.transform.localScale = Vector3.one;

                var mf = tileGo.AddComponent<MeshFilter>();
                mf.sharedMesh = quad;
                var mr = tileGo.AddComponent<MeshRenderer>();
                if (untilled != null) mr.sharedMaterial = untilled;
                renderers[i] = mr;
            }

            ActivePlotViews.Add(new PlotVisualInstance
            {
                Record = rec,
                Root = root,
                SharedQuadMesh = quad,
                UntilledMat = untilled,
                DryTilledMat = dryTilled,
                WetTilledMat = wetTilled,
                TileRenderers = renderers,
                ObservedStates = new FarmableTileState[count],
                ObservedWet = new bool[count],
                ObservedCropGuids = new long[count],
                CropViews = new FarmableCropView[count],
            });
            Write("plot visual created for id=" + rec.InstanceGuid + " tiles=" + count);
        }

        private static void UpdatePlotVisual(PlotVisualInstance vis, RuntimeAssetResolutionContext ctx)
        {
            if (vis.Root == null) return;
            var snap = vis.Record.LatestTiles;
            if (snap == null) return;

            int count = System.Math.Min(snap.Length, vis.TileRenderers.Length);
            for (int i = 0; i < count; ++i)
            {
                var tile = snap[i];
                var prevState = vis.ObservedStates[i];
                bool prevWet = vis.ObservedWet[i];
                long prevCrop = vis.ObservedCropGuids[i];

                if (tile.State != prevState || tile.IsWet != prevWet)
                {
                    var mr = vis.TileRenderers[i];
                    if (mr != null)
                    {
                        var targetMat = tile.State == FarmableTileState.Untilled
                            ? vis.UntilledMat
                            : (tile.IsWet ? vis.WetTilledMat : vis.DryTilledMat);
                        if (targetMat != null) mr.sharedMaterial = targetMat;
                    }
                    vis.ObservedWet[i] = tile.IsWet;
                }

                // Manage native FarmableCropView 3D model lifecycle per tile.
                bool shouldHaveCrop = tile.State >= FarmableTileState.Seed && tile.CropGuid != 0;
                if (!shouldHaveCrop)
                {
                    if (vis.CropViews[i] != null)
                    {
                        if (prevState == FarmableTileState.Harvestable)
                            try { vis.CropViews[i].Harvest(); } catch { }
                        UnityObject.Destroy(vis.CropViews[i].gameObject);
                        vis.CropViews[i] = null;
                        vis.ObservedCropGuids[i] = 0;
                    }
                }
                else
                {
                    if (vis.CropViews[i] == null || prevCrop != tile.CropGuid)
                    {
                        if (vis.CropViews[i] != null)
                        {
                            UnityObject.Destroy(vis.CropViews[i].gameObject);
                            vis.CropViews[i] = null;
                        }
                        vis.CropViews[i] = TrySpawnCropView(ctx, tile.CropGuid, vis.TileRenderers[i]?.transform);
                        vis.ObservedCropGuids[i] = tile.CropGuid;
                        if (vis.CropViews[i] != null)
                            try { vis.CropViews[i].SetState(FarmableTileState.Empty, tile.State); } catch { }
                    }
                    else if (tile.State != prevState)
                    {
                        try { vis.CropViews[i].SetState(prevState, tile.State); } catch { }
                    }
                }

                vis.ObservedStates[i] = tile.State;
            }
        }

        private static FarmableCropView TrySpawnCropView(RuntimeAssetResolutionContext ctx, long cropGuid, Transform parent)
        {
            if (ctx == null || parent == null || cropGuid == 0) return null;
            try
            {
                if (!ctx.TryFindWrapperImpl(MakeGuid(cropGuid), out var assetBase, true)) return null;
                var cropAsset = assetBase?.TryCast<FarmableCropDataAsset>();
                var prefab = cropAsset?.CropView;
                if (prefab == null) return null;
                var instance = UnityObject.Instantiate(prefab, parent);
                if (instance != null)
                {
                    instance.transform.localPosition = Vector3.zero;
                    instance.transform.localRotation = Quaternion.identity;
                }
                return instance;
            }
            catch (Exception e)
            {
                Error("spawn-crop-view", e);
                return null;
            }
        }

        private static UnityMesh BuildHorizontalQuadMesh(float halfSize)
        {
            var mesh = new UnityMesh { name = "NRFWFarmTileQuad" };
            var verts = new Il2CppStructArray<Vector3>(4);
            verts[0] = new Vector3(-halfSize, 0f, -halfSize);
            verts[1] = new Vector3(-halfSize, 0f, halfSize);
            verts[2] = new Vector3(halfSize, 0f, halfSize);
            verts[3] = new Vector3(halfSize, 0f, -halfSize);
            var norms = new Il2CppStructArray<Vector3>(4);
            for (int i = 0; i < 4; ++i) norms[i] = Vector3.up;
            var uvs = new Il2CppStructArray<Vector2>(4);
            uvs[0] = new Vector2(0f, 0f);
            uvs[1] = new Vector2(0f, 1f);
            uvs[2] = new Vector2(1f, 1f);
            uvs[3] = new Vector2(1f, 0f);
            var tris = new Il2CppStructArray<int>(6);
            tris[0] = 0; tris[1] = 1; tris[2] = 2;
            tris[3] = 0; tris[4] = 2; tris[5] = 3;
            mesh.vertices = verts;
            mesh.normals = norms;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Shader FindSoilShader()
        {
            return Shader.Find("Universal Render Pipeline/Lit")
                ?? Shader.Find("Standard")
                ?? Shader.Find("Sprites/Default")
                ?? Shader.Find("Hidden/Internal-Colored")
                ?? Shader.Find("Unlit/Color");
        }

        private static Material CreateSoilMaterial(Shader shader, Color color)
        {
            if (shader == null)
            {
                Write("plot visual WARN: no fallback soil shader found; skipping soil material assignment");
                return null;
            }
            var mat = new Material(shader);
            if (mat.HasProperty("_BaseColor"))
                mat.SetColor("_BaseColor", color);
            if (mat.HasProperty("_Color"))
                mat.SetColor("_Color", color);
            else
                mat.color = color;
            mat.hideFlags = HideFlags.DontSave;
            return mat;
        }
    }
}
