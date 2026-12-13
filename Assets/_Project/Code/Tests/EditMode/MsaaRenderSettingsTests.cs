using NUnit.Framework;
using UnityEditor;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using MaxWorlds.Editor;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-507 turned MSAA on in every render tier (m_MSAA: 1 = disabled, was the prior state). Every
    /// surface in MAX is flat-tinted with no texture, normal map or gradient, so an aliased silhouette
    /// edge is the single most visible artefact on screen — this was the largest share of "Max is low
    /// res and clunky". MV-574 reversed that for the Mobile tier only (MV-1616 then put 4x back, because WebGL and iOS both render Max with the Mobile asset): MSAA 4x at full native iPhone
    /// resolution with HDR was found to be the largest bandwidth item on a tile-based mobile GPU and the
    /// leading cause of iOS heat/battery drain, while <c>BackyardLighting.EnablePostProcessingOnCamera</c>'s
    /// FXAA pass (untouched by this ticket) keeps the image anti-aliased at near-zero extra cost. PC and
    /// WebGL keep MSAA 4x. Either way, turning MSAA on or off must not silently drop the SSAO feature
    /// (m_Active) that's already tuned on both renderers.
    /// </summary>
    public sealed class MsaaRenderSettingsTests
    {
        private const string MobileRpAsset = Stage76RenderScaffold.MobileRpPath;
        private const string PcRpAsset = Stage76RenderScaffold.PcRpPath;
        private const string MobileRendererAsset = Stage76RenderScaffold.MobileRendererPath;
        private const string PcRendererAsset = Stage76RenderScaffold.PcRendererPath;

        private static ScreenSpaceAmbientOcclusion SsaoOf(string rendererPath)
        {
            var renderer = AssetDatabase.LoadAssetAtPath<ScriptableRendererData>(rendererPath);
            Assert.IsNotNull(renderer, $"renderer asset missing: {rendererPath}");
            var ssao = Stage76RenderScaffold.Find(renderer);
            Assert.IsNotNull(ssao, "SSAO renderer feature is missing");
            return ssao;
        }

        [Test]
        public void PcTier_KeepsMsaaEnabled_WithoutDroppingSsao()
        {
            var pipeline = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(PcRpAsset);
            Assert.IsNotNull(pipeline, $"URP asset missing: {PcRpAsset}");

            // The resolved runtime value, not the "m_MSAA: N" text in the .asset file — msaaSampleCount
            // is what URP actually reads when it sets up the render target.
            Assert.GreaterOrEqual(pipeline.msaaSampleCount, 2,
                "MSAA must resolve to at least 2x on PC — flat-shaded geometry has no texture " +
                "detail to hide an aliased silhouette edge, and PC has the bandwidth to spare.");

            Assert.IsTrue(SsaoOf(PcRendererAsset).isActive, "SSAO renderer feature was switched off");
        }

        [Test]
        public void MobileTier_RunsMsaaForMaxsEdges_WithoutDroppingSsao()
        {
            var pipeline = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(MobileRpAsset);
            Assert.IsNotNull(pipeline, $"URP asset missing: {MobileRpAsset}");

            // MV-1616 supersedes MV-574 here: WebGL and iPhone both use quality level 0 (this asset), so with
            // MSAA off Max's thin geometry and his 0.012 m inverted-hull outline crawled on both. Lee's
            // order is 4x; MV-574's heat concern (4x at native res + HDR is the biggest bandwidth item on a
            // tile-based GPU) is accepted and flagged on the ticket. Resolved value, not the source line.
            Assert.AreEqual(4, pipeline.msaaSampleCount,
                "MSAA must resolve to 4x on Mobile (MV-1616) - WebGL and iOS render Max with this asset.");

            // MV-969: SSAO is now the mobile tier's own OFF dial, not a thing that must survive
            // untouched — a depth copy plus AO passes every frame, mostly invisible under Stormdrain's
            // fog, was itself a measured cost on the device (root-cause review 2026-09-26). PC keeps it
            // (see PcTier_KeepsMsaaEnabled_WithoutDroppingSsao, unchanged).
            Assert.IsFalse(SsaoOf(MobileRendererAsset).isActive,
                "SSAO renderer feature is active on Mobile — MV-969 turned this off for GPU cost, and " +
                "nothing about MSAA should turn it back on");
        }
    }
}
