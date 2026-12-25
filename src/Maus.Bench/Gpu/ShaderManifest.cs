namespace Maus.Bench.Gpu;

/// <summary>Un shader à préparer.</summary>
/// <param name="Light">Compilé avec <see cref="ShaderManifest.LightDefines"/> (mode léger).</param>
internal sealed record ShaderEntry(string File, string Entry, string Profile, bool Light)
{
    public (string Name, string Value)[] Defines => Light ? ShaderManifest.LightDefines : [];

    public override string ToString() => $"{File}:{Entry} {Profile}{(Light ? " (mode léger)" : "")}";
}

/// <summary>
/// Tous les shaders demandés par le benchmark, en mode normal et en mode léger : tools/ShaderPack les compile pendant la fabrication de
/// MAUS et ils sont embarqués dans Maus.Bench.dll. Ajouter ici tout nouveau point d'entrée : ShaderManifestTests charge chaque scène et
/// donne ceux qui manquent ou ne servent plus. Un shader oublié n'est pas une panne : il est compilé au lancement (<see cref="ShaderLibrary"/>).
/// </summary>
internal static class ShaderManifest
{
    public static (string Name, string Value)[] LightDefines { get; } = [("MAUS_LIGHT", "1")];

    public static IReadOnlyList<ShaderEntry> All { get; } =
    [
        // Communs aux scènes : plein écran, anticrénelage, halo, image finale, textes.
        .. Both("common.hlsli", "vs_5_0", "FullscreenVS"),
        .. Same("post.hlsl", "ps_5_0", "TemporalPS", "BloomFirstDownPS", "BloomDownPS", "BloomUpPS", "FinalPS", "CopyPS"),
        .. Same("ui.hlsl", "vs_5_0", "UiVS"),
        .. Same("ui.hlsl", "ps_5_0", "UiPS"),

        .. Same("ring.hlsl", "vs_5_0", "RockVS", "ShadowVS"),
        .. Both("ring.hlsl", "ps_5_0", "BackgroundPS", "RockPS"),

        .. Same("battle.hlsl", "cs_5_0", "MotionCS"),
        .. Same("battle.hlsl", "vs_5_0", "SolidVS", "SolidShadowVS", "StoneVS", "StoneShadowVS", "ParticleVS"),
        .. Both("battle.hlsl", "ps_5_0", "GroundPS", "SolidPS", "StonePS", "SmokePS"),
        .. Same("battle.hlsl", "ps_5_0", "FirePS"),

        .. Same("galaxy.hlsl", "cs_5_0", "InitCS", "UpdateCS"),
        .. Same("galaxy.hlsl", "vs_5_0", "StarVS", "GasVS"),
        .. Same("galaxy.hlsl", "ps_5_0", "BackgroundPS", "StarPS", "GasPS"),

        .. Same("materials.hlsl", "vs_5_0", "ObjectVS", "ShadowVS", "FlameVS"),
        .. Both("materials.hlsl", "ps_5_0", "ObjectPS", "SkyPS", "GlassPS", "OcclusionPS", "DustPS", "FocusPS"),
        .. Same("materials.hlsl", "ps_5_0", "FlamePS", "PrefilterPS", "BrdfLutPS"),

        .. Both("fractal.hlsl", "ps_5_0", "FractalPS"),

        // Objectif et pellicule : fichiers de la ville, employés aussi par d'autres scènes du benchmark 2.0.
        .. Both("ville_lens_blur.hlsl", "ps_5_0", "PrefilterPS", "GatherPS", "SmoothPS", "ComposePS"),
        .. Both("ville_lens_blur.hlsl", "ps_5_0", "StreetPrefilterPS", "NearBlockPS", "NearPS", "StreetPS"),
        .. Both("ville_lens_film.hlsl", "ps_5_0", "DownFirstPS", "DownNextPS", "FlarePS", "FilmPS"),
        .. Both("ville_lens_film.hlsl", "ps_5_0", "GhostSourcePS", "SoftFlarePS"),

        .. Both("ville_street.hlsl", "vs_5_0", "BoxVS"),
        .. Both("ville_street.hlsl", "ps_5_0", "OpaquePS"),
        .. Both("ville_buildings.hlsl", "vs_5_0", "KitVS", "KitShadowVS"),
        .. Both("ville_buildings.hlsl", "ps_5_0", "OpaquePS"),
        .. Light("ville_buildings.hlsl", "ps_5_0", "MirrorPS"),
        .. Both("ville_props.hlsl", "vs_5_0", "KitVS", "KitShadowVS"),
        .. Both("ville_props.hlsl", "ps_5_0", "OpaquePS"),
        .. Light("ville_props.hlsl", "ps_5_0", "MirrorPS"),
        .. Both("ville_debris.hlsl", "vs_5_0", "KitVS", "KitShadowVS"),
        .. Both("ville_debris.hlsl", "ps_5_0", "OpaquePS"),
        .. Light("ville_debris.hlsl", "ps_5_0", "MirrorPS"),
        .. Both("ville_signs.hlsl", "vs_5_0", "KitVS", "KitShadowVS", "HaloVS"),
        .. Both("ville_signs.hlsl", "ps_5_0", "OpaquePS", "HaloPS"),
        .. Light("ville_signs.hlsl", "ps_5_0", "MirrorPS"),
        .. Both("ville_alley.hlsl", "vs_5_0", "KitVS", "KitShadowVS"),
        .. Both("ville_alley.hlsl", "ps_5_0", "OpaquePS", "GroundPS", "BackingPS"),
        .. Light("ville_alley.hlsl", "ps_5_0", "MirrorPS", "BackingMirrorPS", "ResolvePS"),
        .. Light("ville_mirror.hlsl", "ps_5_0", "FirstDownPS", "DownPS"),
        .. Both("ville_water.hlsl", "ps_5_0", "CopyPS", "DownPS"),
        .. Both("ville_lighting.hlsl", "ps_5_0", "ResolvePS"),
        .. Both("ville_lumieres_feux.hlsl", "vs_5_0", "LampVS"),
        .. Both("ville_lumieres_feux.hlsl", "ps_5_0", "LampPS"),
        .. Both("ville_lumieres_phares.hlsl", "vs_5_0", "BeamVS"),
        .. Both("ville_lumieres_phares.hlsl", "ps_5_0", "BeamPS"),
        .. Same("ville_lumieres_ruelle.hlsl", "ps_5_0", "AirPS"),
        .. Light("ville_reflections.hlsl", "ps_5_0", "GroundPS"),
        .. Light("ville_reflections_glass.hlsl", "ps_5_0", "GlassPS"),
        .. Both("ville_reflections_lamps.hlsl", "vs_5_0", "LampVS"),
        .. Both("ville_reflections_lamps.hlsl", "ps_5_0", "LampPS"),
        .. Light("ville_reflections_streak.hlsl", "ps_5_0", "CopyPS", "StreakPS"),
        .. Same("ville_rays_trace.hlsl", "ps_5_0", "LitPS", "LitDownPS", "StorePS", "SamplePS"),
        .. Same("ville_rays_trace.hlsl", "cs_5_0", "TraceCS"),
        .. Same("ville_rays_sort.hlsl", "cs_5_0", "PlanCS", "StartCS", "ListCS", "ListBounceCS"),
        .. Same("ville_rays_bounce.hlsl", "cs_5_0", "BounceCS"),
        .. Same("ville_rays_ground.hlsl", "cs_5_0", "TouchedCS"),
        .. Same("ville_rays_buildings.hlsl", "cs_5_0", "TouchedCS"),
        .. Same("ville_rays_props.hlsl", "cs_5_0", "TouchedCS"),
        .. Same("ville_rays_signs.hlsl", "cs_5_0", "TouchedCS"),
        .. Same("ville_rays_debris.hlsl", "cs_5_0", "TouchedCS"),
        .. Same("ville_rays_alley.hlsl", "cs_5_0", "TouchedCS"),
        .. Same("ville_rays_resolve.hlsl", "ps_5_0", "GatherPS", "ComposePS"),
        .. Light("ville_atmosphere.hlsl", "ps_5_0", "ResolvePS"),
        .. Same("ville_atmosphere.hlsl", "ps_5_0", "MarchPS", "SettlePS", "ComposePS"),
        .. Both("ville_rain.hlsl", "cs_5_0", "SimulateCS", "SimulateHitsCS"),
        .. Both("ville_rain.hlsl", "vs_5_0", "StreakVS", "CrownVS", "SpatterVS"),
        .. Both("ville_rain.hlsl", "ps_5_0", "StreakPS", "CrownPS", "SpatterPS"),
        .. Both("ville_rain_curtain.hlsl", "vs_5_0", "CurtainVS"),
        .. Both("ville_rain_curtain.hlsl", "ps_5_0", "CurtainPS"),
        .. Both("ville_rain_ground.hlsl", "vs_5_0", "RingVS"),
        .. Both("ville_rain_ground.hlsl", "ps_5_0", "RingPS", "RunoffPS"),
        .. Both("ville_rain_veil.hlsl", "ps_5_0", "DownPS", "VeilPS", "VeilUpPS"),

        .. Both("trounoir_geodesic.hlsl", "ps_5_0", "TrouNoirPS"),

        .. Both("desert_air.hlsl", "ps_5_0", "CopyVeilPS", "MarchPS", "SettlePS", "ComposePS"),
        .. Both("desert_ground.hlsl", "ps_5_0", "GroundPS"),
        .. Both("desert_grains.hlsl", "vs_5_0", "GrainVS"),
        .. Both("desert_grains.hlsl", "ps_5_0", "GrainPS"),

        .. Both("terre_orbit.hlsl", "ps_5_0", "TerrePS", "TerreFlowPS"),

        .. Both("montagne.hlsl", "ps_5_0", "MountainPS", "AmbientPS", "GroundBakePS"),
        .. Both("montagne.hlsl", "cs_5_0", "ForestBaseCS"),
        .. Both("montagne_lens.hlsl", "ps_5_0", "ReducePS", "ComposePS"),

        .. Both("gouttes_scene.hlsl", "ps_5_0", "GouttesPS", "GouttesUnpackPS", "GouttesBoxesPS", "GouttesHeightPS", "GouttesTopPS", "GouttesGlassPS", "GouttesEnvPS", "GouttesEnvBlurPS"),
        .. Both("gouttes_filter.hlsl", "ps_5_0", "GouttesCompositePS", "GouttesLayerDownPS"),
    ];

    /// <summary>Demandés avec les définitions du mode : une version pour le mode normal, une pour le mode léger.</summary>
    private static IEnumerable<ShaderEntry> Both(string file, string profile, params string[] entries) =>
        [.. Same(file, profile, entries), .. Light(file, profile, entries)];

    /// <summary>Demandés sans définition : la même version dans les deux modes, ou un shader du seul mode normal.</summary>
    private static IEnumerable<ShaderEntry> Same(string file, string profile, params string[] entries) =>
        entries.Select(entry => new ShaderEntry(file, entry, profile, Light: false));

    /// <summary>Demandés seulement en mode léger.</summary>
    private static IEnumerable<ShaderEntry> Light(string file, string profile, params string[] entries) =>
        entries.Select(entry => new ShaderEntry(file, entry, profile, Light: true));
}
