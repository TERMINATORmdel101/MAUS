using System.Numerics;
using System.Runtime.InteropServices;
using Maus.Bench.Gpu;

namespace Maus.Bench.Scenes.Ville;

/// <summary>
/// Atmosphère : ciel de nuit couvert, éclairé par la ville ; brume en amas qui dérivent avec le vent, plus dense au ras du sol mouillé ;
/// lumière des lampes diffusée dans l'air humide (halos et cônes sous les lampadaires) ; grain de la brume au loin, qui mange le fond.
/// Un seul shader pour l'image (passe 7) et pour l'image dans le sol (passe 3 bis) : là, il ne compte que le trajet du sol à l'objet,
/// la passe 7 ajoutant celui de la caméra au sol.
/// Lumière volumique (passe 7, hors mode léger) : une marche de rayons en demi-résolution (MarchScale), éclairée par les sources réelles du tampon
/// des lumières (t9 à t11 : lampadaires, vitrines, enseignes, distributeurs, lanternes) avec l'ombre fixe des lampadaires (t12, t13) ;
/// la décroissance de chaque source est intégrée exactement sur chaque pas, sans pic de bruit près d'elle. Brume et pluie la diffusent,
/// chacune avec sa loi : la brume vers l'avant (halos), la pluie aussi de côté (cônes sous les lampadaires). Un filtrage temporel
/// (historique reprojeté, borné par le voisinage) la stabilise, puis une remontée en pleine résolution qui respecte les bords la pose.
/// L'historique suit le fond, sauf là où de la vapeur passe devant : la marche écrit son mouvement à part, et il la suit.
/// Les lumières de la ruelle sont en fin du tampon, mais ni la brume ni la pluie ne les y lisent (PLAN.md) : la ruelle garde ses lampes
/// de mur calculées une à une et une grille de lumière à elle. Seule la vapeur les lit dans le tampon.
/// Image dans le sol et mode léger : l'ancienne brume, lampes une à une et grille fixe de toutes les lumières, faite au chargement.
/// Brume vivante, partout : nappes basses au ras du sol, écharpes à mi-hauteur. Vapeur (lumière
/// volumique seulement, MAUS_VILLE_SANS=vapeur la retire) : quelques panaches sur des bouches réelles (<see cref="PlumeSources"/>),
/// marchés à part sur le tronçon du rayon qui traverse leur boîte, éclairés par les mêmes sources que la brume.
/// </summary>
internal sealed class VilleAtmosphere : IVilleModule, IVilleResolve, IVilleMirroredResolve
{
    // Grille de lumière dans l'air : mêmes valeurs dans ville_atmosphere.hlsl (Grid*). Une tranche par hauteur, posées l'une sous l'autre,
    // une rangée vide entre deux tranches pour que le filtrage ne mélange pas deux hauteurs.
    internal const float GridXMin = -8f;
    internal const float GridXStep = 1f;
    internal const int GridXCount = 41;
    internal const float GridYStep = 1.5f;
    internal const int GridYCount = 15;
    internal const float GridZMin = -60f;
    internal const float GridZStep = 2f;
    internal const int GridZCount = 291;

    /// <summary>Extinction de la brume au ras du sol, par mètre : environ 350 m de visibilité sous la pluie, la nuit.</summary>
    internal const float MistDensity = 0.005f;

    /// <summary>Part de la grille (avec la diffusion égale dans toutes les directions, 1 / 4π) et des lampes dans la lumière de la brume, et force du grain lointain : réglées sur capture.</summary>
    private const float GridScale = 0.05f;
    private const float LampScale = 1.4f;
    private const float Grain = 0.6f;

    /// <summary>Distance au rayon au-delà de laquelle une lampe n'éclaire plus la brume qu'il traverse (fondu sur le dernier tiers).</summary>
    private const float AirReach = 12f;

    /// <summary>
    /// Part des sources du tampon dans la lumière volumique (la loi de diffusion porte déjà le 1 / 4π). Réglée sur capture : plus
    /// forte, elle rend le cône du lampadaire trop fort dans la brume et le fond de la rue laiteux.
    /// </summary>
    private const float VolumeScale = 0.55f;

    /// <summary>Part des faces lumineuses et des vitrines devant celle des lampadaires : nombreuses et larges, elles voileraient la rue.</summary>
    private const float PanelScale = 0.4f;

    /// <summary>
    /// Diffusion de la lumière par les gouttes de pluie, par mètre (lumière volumique seulement). La brume renvoie surtout vers l'avant :
    /// seule, elle ne fait qu'un halo autour de la vasque. La pluie renvoie aussi de côté : c'est elle qui dessine le cône sous un
    /// lampadaire, coupé net par le bord de la vasque et par l'ombre du mât. Réglée sur capture.
    /// </summary>
    private const float RainScatter = 0.008f;

    /// <summary>Part des faces lumineuses et des vitrines dans la lumière de la pluie : un halo coloré devant l'enseigne, sans délaver la rue.</summary>
    private const float RainPanelScale = 0.1f;

    /// <summary>Part de l'historique gardée à chaque image (une douzaine d'images fondues).</summary>
    private const float HistoryKeep = 0.92f;

    /// <summary>
    /// Taille de la marche dans l'air devant celle de l'image : la moitié. Essayé sur capture (1440p) : aux trois quarts, 11 ms de
    /// plus pour un écart moyen de 0,05 sur 255 et d'au plus 1,4 sur 255 par carré de 64 pixels, rien à l'œil ni au scintillement
    /// (--sequence 8) ; au quart, rien non plus. La lumière volumique est lisse, et la pose suit déjà les bords d'après la profondeur
    /// entière : plus de rayons ne servirait pas l'image.
    /// </summary>
    internal const float MarchScale = 0.5f;

    /// <summary>Panaches au plus (PlumeMost dans ville_atmosphere.hlsl).</summary>
    internal const int PlumeMost = 8;

    /// <summary>Lacet du panache (m par seconde d'âge), somme de ses trois ondes, et élargissement par seconde d'âge : mêmes valeurs que PlumeCenter.</summary>
    internal const float PlumeSway = 0.12f;
    internal const float PlumeAgeWidening = 0.08f;
    private const float PlumeSwayMost = 1f + 0.6f + 0.3f;

    /// <summary>Le panache s'arrête à 1,5 rayon de son centre (PlumeSteam : r² &lt; 2,25).</summary>
    private const float PlumeEdge = 1.5f;

    /// <summary>Part du vent de la rue que la vapeur prend à 8 m au-dessus de sa bouche (PlumeWindTop du shader) : le fond du canyon est abrité.</summary>
    internal const float PlumeWindTop = 0.4f;

    private IPipeline? _resolve;
    private IPipeline? _halo;
    private IBuffer? _halos;
    private int _haloCount;
    private IPipeline? _march;
    private IPipeline? _settle;
    private IPipeline? _compose;
    private IBuffer? _lamps;
    private IBuffer? _plumeBuffer;
    private AirPlumeSource[] _plumeSources = [];
    private AirPlume[] _plumes = [];
    private Vector4[] _plumeKeys = [];
    private ITexture? _grid;
    private ITexture? _alleyGrid;
    private ITexture? _noise;
    private ITexture? _marchImage;
    private ITexture? _steamImage;
    private ITexture[] _history = [];
    private RenderSize _marchSize;
    private int _lampCount;
    private int _streetLamps;
    private int _current;
    private bool _historyValid;
    private float _historyTime;
    private bool _volume;

    public string Name => "brume";

    public void Load(VilleLoad load)
    {
        // Lumière volumique : pas en mode léger (cartes intégrées), ni avec MAUS_VILLE_SANS=volume (pour mesurer son coût).
        _volume = !load.Light && !VilleDevelopment.IsRemoved("volume");
        var lamps = Lamps(load.Layout);
        _lampCount = lamps.Length;
        _lamps = load.Device.CreateBuffer(new BufferDesc(lamps.Length * 32L, BufferUsage.Structured, 32, "Ville : lampes dans la brume"), MemoryMarshal.AsBytes(lamps.AsSpan()));
        _streetLamps = load.Layout.Lamps.Count;
        _noise = CreateNoiseTile(load.Device);
        if (!_volume)
        {
            // Même format pour l'image et pour l'image dans le sol (VilleTargets.MirrorFormat) : un seul pipeline.
            _grid = CreateGrid(load.Device, GridCells(load.Layout), "Ville : lumière dans la brume");
            _resolve = load.Device.CreatePipeline(
                load.Resolve("Ville : atmosphère", load.Shader("ville_atmosphere.hlsl", "ResolvePS", "ps_5_0"), BlendMode.Premultiplied));
        }

        // Lueur des enseignes : sans elles (MAUS_VILLE_SANS=enseignes), rien à faire luire.
        var halos = VilleDevelopment.IsRemoved("enseignes") ? [] : VilleSigns.Halos(VilleSignDesign.For(load.Layout));
        _haloCount = halos.Length;
        if (_haloCount > 0)
        {
            _halos = load.Device.CreateBuffer(new BufferDesc(halos.Length * (long)VilleSignHalo.Size, BufferUsage.Structured, VilleSignHalo.Size, "Ville : lueur des enseignes"), MemoryMarshal.AsBytes(halos.AsSpan()));
            _halo = load.Device.CreatePipeline(new GraphicsPipelineDesc(
                "Ville : lueur des enseignes", load.Shader("ville_signs.hlsl", "HaloVS", "vs_5_0"), load.Shader("ville_signs.hlsl", "HaloPS", "ps_5_0"), [],
                BlendMode.Additive, DepthMode.None, CullMode.None, [PixelFormat.Rgba16Float]));
        }

        if (_volume)
        {
            var march = MarchSize(load.Targets.Size);
            _marchSize = march;
            _alleyGrid = CreateGrid(load.Device, GridCells(load.Layout, alleyOnly: true), "Ville : lumière de la ruelle dans l'air");
            _marchImage = load.Device.CreateTexture(TextureDesc.Target(march.Width, march.Height, PixelFormat.Rgba16Float, "Ville : lumière volumique, marche"));
            _steamImage = load.Device.CreateTexture(TextureDesc.Target(march.Width, march.Height, PixelFormat.Rgba16Float, "Ville : lumière volumique, mouvement de la vapeur"));
            _history =
            [
                load.Device.CreateTexture(TextureDesc.Target(march.Width, march.Height, PixelFormat.Rgba16Float, "Ville : lumière volumique, historique A")),
                load.Device.CreateTexture(TextureDesc.Target(march.Width, march.Height, PixelFormat.Rgba16Float, "Ville : lumière volumique, historique B")),
            ];
            // Vapeur et fumée (MAUS_VILLE_SANS=vapeur les retire) : sans le mobilier ni la ruelle, pas de bouche, donc pas de panache.
            _plumeSources = VilleDevelopment.IsRemoved("vapeur")
                ? []
                : PlumeSources(street: !VilleDevelopment.IsRemoved("mobilier"), alley: !VilleDevelopment.IsRemoved("ruelle"));
            _plumes = new AirPlume[Math.Max(_plumeSources.Length, 1)];
            _plumeKeys = PlumeKeys(_plumeSources, load.Layout);
            Fill(_plumeSources, 0f, _plumes, _plumeKeys);
            _plumeBuffer = load.Device.CreateBuffer(new BufferDesc(_plumes.Length * (long)AirPlume.Size, BufferUsage.Structured, AirPlume.Size, "Ville : vapeur"), MemoryMarshal.AsBytes(_plumes.AsSpan()));
            _march = load.Device.CreatePipeline(load.Resolve("Ville : lumière volumique, marche", load.Shader("ville_atmosphere.hlsl", "MarchPS", "ps_5_0"), BlendMode.Opaque)
                with { RenderTargets = [PixelFormat.Rgba16Float, PixelFormat.Rgba16Float] });
            _settle = load.Device.CreatePipeline(load.Resolve("Ville : lumière volumique, historique", load.Shader("ville_atmosphere.hlsl", "SettlePS", "ps_5_0"), BlendMode.Opaque));
            _compose = load.Device.CreatePipeline(load.Resolve("Ville : lumière volumique, pose", load.Shader("ville_atmosphere.hlsl", "ComposePS", "ps_5_0"), BlendMode.Premultiplied));
        }
    }

    public void Resolve(VilleFrame frame)
    {
        var cmd = frame.Commands;
        if (!_volume)
        {
            cmd.SetPipeline(_resolve!);
            SetConstants(frame);
            cmd.SetBuffer(0, _lamps);
            cmd.SetTexture(1, _grid);
            cmd.SetTexture(2, _noise);
            cmd.SetTexture(8, frame.Post.Depth);
            frame.Context.DrawFullscreenInBands(2);
            cmd.SetBuffer(0, null);
            DrawHalos(cmd);
            return;
        }

        // Historique : repris si le temps avance d'une image ; après un saut (plan de capture) ou au départ, la marche seule.
        var time = frame.Constants.Time;
        var past = _historyValid && time > _historyTime && time - _historyTime < 0.25f ? time - _historyTime : 0f;
        var keep = past > 0f ? HistoryKeep : 0f;
        _historyValid = true;
        _historyTime = time;
        var previous = _history[_current];
        _current ^= 1;
        var settled = _history[_current];

        var march = _marchSize;
        SetConstants(frame, new Vector4(_streetLamps, VolumeScale, keep, PanelScale), new Vector4(march.Width, march.Height, RainScatter, RainPanelScale));

        // 1. Marche dans l'air, vers son image à elle et celle du mouvement de la vapeur ; en deux bandes (délai de Windows sur une carte
        // lente). Les panaches de l'instant : vent et boîtes d'après le temps seul.
        Fill(_plumeSources, time, _plumes, _plumeKeys, past);
        cmd.UpdateBuffer<AirPlume>(_plumeBuffer!, _plumes);
        cmd.SetRenderTargets([_marchImage!, _steamImage!], null);
        cmd.SetPipeline(_march!);
        cmd.SetBuffer(0, _lamps);
        cmd.SetTexture(1, _alleyGrid);
        cmd.SetTexture(2, _noise);
        cmd.SetBuffer(5, _plumeBuffer);
        cmd.SetTexture(8, frame.Post.Depth);
        DrawMarchInBands(cmd, march, 2);
        cmd.SetBuffer(0, null);
        cmd.SetBuffer(5, null);

        // 2. Historique reprojeté, borné par le voisinage de la marche.
        cmd.SetRenderTarget(settled);
        cmd.SetPipeline(_settle!);
        cmd.SetTexture(3, _marchImage);
        cmd.SetTexture(4, previous);
        cmd.SetTexture(6, _steamImage);
        cmd.Draw(3);
        cmd.SetTexture(3, null);
        cmd.SetTexture(4, null);
        cmd.SetTexture(6, null);

        // 3. Remontée en pleine résolution, d'après la profondeur, avec ciel et grain, dans l'image HDR (cible attendue de la passe).
        cmd.SetRenderTarget(frame.Post.HdrColor);
        cmd.SetPipeline(_compose!);
        cmd.SetTexture(4, settled);
        frame.Context.DrawFullscreenInBands(2);
        cmd.SetTexture(4, null);
        DrawHalos(cmd);
    }

    // Lueur des enseignes dans l'air mouillé : par-dessus la brume, qui l'éteindrait devant le ciel, et avant l'anticrénelage, qui lisse le
    // bord de ce qui passe devant. La profondeur est encore en t8.
    private void DrawHalos(ICommandList cmd)
    {
        if (_haloCount == 0)
        {
            return;
        }

        cmd.SetPipeline(_halo!);
        cmd.SetBuffer(0, _halos);
        cmd.Draw(6, _haloCount);
        cmd.SetBuffer(0, null);
    }

    public void ResolveMirrored(VilleFrame frame)
    {
        var cmd = frame.Commands;
        cmd.SetPipeline(_resolve!);
        SetConstants(frame);
        cmd.SetBuffer(0, _lamps);
        cmd.SetTexture(1, _grid);
        cmd.SetTexture(2, _noise);
        cmd.Draw(3);
        cmd.SetBuffer(0, null);
    }

    public void Dispose()
    {
        _resolve?.Dispose();
        _halo?.Dispose();
        _halos?.Dispose();
        _march?.Dispose();
        _settle?.Dispose();
        _compose?.Dispose();
        _lamps?.Dispose();
        _plumeBuffer?.Dispose();
        _grid?.Dispose();
        _alleyGrid?.Dispose();
        _noise?.Dispose();
        _marchImage?.Dispose();
        _steamImage?.Dispose();
        foreach (var texture in _history)
        {
            texture.Dispose();
        }
    }

    /// <summary>
    /// Dérive de la brume au temps donné : intégrale du vent de <see cref="VilleWeather"/>, qui ne dépend que du temps. Le même
    /// instant donne la même brume, quel que soit le chemin pour y arriver.
    /// </summary>
    internal static Vector2 Drift(float time) => new(
        (1.5f * time) - (0.7f / 0.23f * MathF.Cos(time * 0.23f)),
        -0.3f / 0.17f * MathF.Cos(time * 0.17f));

    /// <summary>
    /// Panaches de vapeur, chacun sur une bouche dessinée : dans la rue, les plaques d'égout que le trajet longe (z = 40 à 130) et un
    /// avaloir du caniveau de gauche ; dans la ruelle, la fenêtre de cuisine et deux climatiseurs. Peu de sources, à des places et des
    /// forces inégales. street : plaques et avaloir (module mobilier), alley : la ruelle.
    /// </summary>
    internal static AirPlumeSource[] PlumeSources(bool street = true, bool alley = true)
    {
        var plumes = new List<AirPlumeSource>();
        if (street)
        {
            // Plaques d'égout, dans l'ordre du trajet : une forte, une faible, une moyenne. La vapeur fuit par le joint ; plus elle est forte,
            // plus elle est chaude, et plus elle monte avant de se condenser.
            float[] strength = [1f, 0.42f, 0.78f];
            var k = 0;
            foreach (var piece in VilleProps.Ground)
            {
                if (piece.Kind != VilleGroundKind.Manhole || piece.At.Z < 40f || piece.At.Z > 130f)
                {
                    continue;
                }

                var s = strength[k % strength.Length];
                plumes.Add(new AirPlumeSource(
                    "plaque d'égout", piece.At + new Vector3(0f, 0.02f, 0f), 0.33f, Vector3.Zero, 1f,
                    40f * s, 1.0f + (0.2f * s), 1.6f + (0.6f * s), 1.7f + (2.9f * k), 0.2f, 0.2f, 3.2f + (0.8f * s), 0.6f, 0.35f + (0.9f * s), true));
                k++;
            }

            // L'avaloir de gauche le plus proche après z = 35 : un filet plus mince, qui monte de la grille.
            foreach (var piece in VilleProps.Ground)
            {
                if (piece.Kind == VilleGroundKind.Drain && piece.Side > 0f && piece.At.Z > 35f)
                {
                    plumes.Add(new AirPlumeSource(
                        "avaloir", piece.At + new Vector3(0f, 0.01f, 0f), 0.3f, Vector3.Zero, 1f,
                        5f, 0.7f, 1.6f, 23.3f, 0.22f, 0.2f, 3.5f, 0.75f, 0.35f, false));
                    break;
                }
            }
        }

        if (alley)
        {
            // Fenêtre de cuisine : la buée sort par le haut du cadre, longe le mur, puis le vent de la ruelle la couche.
            var kitchen = VilleAlley.KitchenWindow;
            plumes.Add(new AirPlumeSource(
                "fenêtre de cuisine", new Vector3(kitchen.X, kitchen.Y + 0.32f, VilleAlley.ZMin + 0.12f), 0.3f, new Vector3(0f, 0f, 0.35f), 1.2f,
                8f, 0.5f, 2.2f, 31.9f, 0.24f, 0.15f, 5f, 0.5f, 0.12f, false));

            // Climatiseurs du fond (mur nord) et du mur sud, devant la caméra à t = 90 : souffle tiède par la grille, vers le milieu de la ruelle.
            foreach (var (x, y, wall) in VilleAlley.AirConditioners)
            {
                if (x < 15f || y > 4f)
                {
                    continue;
                }

                var away = wall < (VilleAlley.ZMin + VilleAlley.ZMax) / 2f ? 1f : -1f;
                var far = x > 25f;
                plumes.Add(new AirPlumeSource(
                    "climatiseur", new Vector3(x, y, wall + (away * 0.55f)), 0.22f, new Vector3(0f, 0f, away * (far ? 0.9f : 0.8f)), 0.5f,
                    far ? 6f : 4f, 0.4f, 1.7f, far ? 41.7f : 47.3f, 0.26f, 0.15f, 4.5f, 0.35f, 0.12f, false));
            }
        }

        return [.. plumes.Take(PlumeMost)];
    }

    /// <summary>
    /// D'où vient l'essentiel de la lumière de chaque panache, à 1,2 m au-dessus de sa bouche : somme des directions des sources, chacune
    /// selon ce qu'elle y envoie, sans ombre. xyz : direction ; w : part de cette lumière-là, 0 si elle vient de partout. Les lumières sont
    /// fixes : calculé une fois. Le shader en tire les creux et les bosses des volutes.
    /// </summary>
    internal static Vector4[] PlumeKeys(IReadOnlyList<AirPlumeSource> sources, VilleLayout layout)
    {
        var (lights, _) = VilleLightList.Create(layout, light: false);
        var keys = new Vector4[sources.Count];
        for (var i = 0; i < keys.Length; i++)
        {
            var at = sources[i].Mouth + new Vector3(0f, 1.2f, 0f);
            var inAlley = at.X > VilleLayout.FacadeX;
            var sum = Vector3.Zero;
            var total = 0f;
            void Add(Vector3 position, float reach, float strength, bool down)
            {
                var to = position - at;
                var d2 = MathF.Max(to.LengthSquared(), 0.01f);
                if (d2 >= reach * reach)
                {
                    return;
                }

                // Un lampadaire n'éclaire qu'en dessous de lui, à 47 degrés au plus (Emission de ville_lights.hlsli).
                var direction = to / MathF.Sqrt(d2);
                var given = strength / (d2 + 0.1f) * (down ? 0.05f + Math.Clamp((direction.Y - 0.6f) / 0.14f, 0f, 1f) : 1f);
                sum += direction * given;
                total += given;
            }

            if (inAlley)
            {
                foreach (var l in VilleAlley.Lights)
                {
                    Add(l.Position, l.Radius, l.Intensity, false);
                }
            }
            else
            {
                foreach (var l in lights)
                {
                    Add(l.Position, l.Radius, l.Strength, l.Kind.X == VilleLightKind.Lamp);
                }
            }

            var length = sum.Length();
            keys[i] = length > 1e-4f ? new Vector4(sum / length, length / total) : default;
        }

        return keys;
    }

    /// <summary>
    /// Panaches de l'instant : le vent de <see cref="VilleWeather"/> et la boîte où chacun peut être, d'après le temps seul (mêmes formules
    /// que PlumeCenter : jet amorti, vent abrité près de la bouche, lacet, rayon). Une place sans panache reçoit une boîte vide.
    /// <paramref name="keys"/> : <see cref="PlumeKeys"/>, ou rien (lumière de partout). <paramref name="past"/> : durée écoulée depuis
    /// l'image précédente, pour le mouvement de la vapeur.
    /// </summary>
    internal static void Fill(ReadOnlySpan<AirPlumeSource> sources, float time, Span<AirPlume> output, ReadOnlySpan<Vector4> keys = default, float past = 0f)
    {
        var weather = VilleWeather.At(time);
        var wind = new Vector2(weather.Z, weather.W);
        for (var i = 0; i < output.Length; i++)
        {
            if (i >= sources.Length)
            {
                var nowhere = new Vector4(0f, -1000f, 0f, 0f);
                output[i] = new AirPlume(default, default, default, default, default, nowhere, nowhere, default);
                continue;
            }

            var s = sources[i];
            var low = new Vector3(float.MaxValue);
            var high = new Vector3(float.MinValue);
            const int Steps = 24;
            for (var k = 0; k <= Steps; k++)
            {
                var age = s.Life * k / Steps;
                var h = s.Rise * age;
                var jet = s.Push * (s.PushTime * (1f - MathF.Exp(-age / s.PushTime)));
                var drift = wind * (float.Lerp(s.Shelter, PlumeWindTop, Math.Clamp(h / 8f, 0f, 1f)) * age);
                var center = s.Mouth + jet + new Vector3(drift.X, h, drift.Y);
                var reach = (PlumeEdge * (s.Radius + (s.Widening * h) + (PlumeAgeWidening * age))) + (PlumeSway * PlumeSwayMost * age) + 0.15f;
                low = Vector3.Min(low, center - new Vector3(reach, 0f, reach));
                high = Vector3.Max(high, center + new Vector3(reach, 0f, reach));
            }

            low.Y = s.Mouth.Y - (PlumeEdge * s.Radius);
            high.Y = s.Mouth.Y + (s.Rise * s.Life);
            output[i] = new AirPlume(
                new Vector4(s.Mouth, s.Radius),
                new Vector4(s.Push, s.PushTime),
                new Vector4(s.Density, s.Rise, s.FadeHeight, s.Seed),
                new Vector4(s.Widening, s.Shelter, s.Life, s.Puffs),
                new Vector4(wind.X, wind.Y, s.Condensing, s.Leaks ? 1f : 0f),
                new Vector4(low, past),
                new Vector4(high, 0f),
                i < keys.Length ? keys[i] : default);
        }
    }

    /// <summary>
    /// Enveloppe d'un panache en p à l'instant donné, sans sa matière (bruit et bouffées) : mêmes formules que PlumeCenter et PlumeSteam
    /// (ville_atmosphere.hlsl). Là où elle est nulle, la densité du shader l'est aussi. Sert aux tests (boîte, place de la vapeur).
    /// </summary>
    internal static float PlumeEnvelope(in AirPlume plume, float time, Vector3 p)
    {
        var dy = p.Y - plume.Source.Y;
        var h = MathF.Max(dy, 0f);
        var age = h / plume.Look.Y;
        var life = plume.Spread.Z;
        if (age >= life)
        {
            return 0f;
        }

        var seed = plume.Look.W;
        var born = time - age;
        var tau = MathF.Max(plume.Push.W, 1e-3f);
        var jet = new Vector3(plume.Push.X, plume.Push.Y, plume.Push.Z) * (tau * (1f - MathF.Exp(-age / tau)));
        var drift = new Vector2(plume.Wind.X, plume.Wind.Y) * (float.Lerp(plume.Spread.Y, PlumeWindTop, Math.Clamp(h / 8f, 0f, 1f)) * age);
        var sway = new Vector2(
            MathF.Sin((born * 1.31f) + (seed * 5.1f)) + (0.6f * MathF.Sin((born * 2.73f) + (seed * 2.3f))) + (0.3f * MathF.Sin((born * 5.9f) + (seed * 4.7f))),
            MathF.Sin((born * 1.07f) + (seed * 3.7f)) + (0.6f * MathF.Sin((born * 3.11f) + (seed * 1.3f))) + (0.3f * MathF.Sin((born * 5.3f) + (seed * 2.9f)))) * (PlumeSway * age);
        var center = new Vector3(plume.Source.X, plume.Source.Y, plume.Source.Z) + jet + new Vector3(drift.X + sway.X, h, drift.Y + sway.Y);
        var radius = plume.Source.W + (plume.Spread.X * h) + (PlumeAgeWidening * age);
        var off = p - center;
        off.Y = MathF.Min(dy, 0f);
        var r2 = off.LengthSquared() / (radius * radius);
        if (r2 >= PlumeEdge * PlumeEdge)
        {
            return 0f;
        }

        var thin = plume.Source.W * plume.Source.W / (radius * radius);
        var seen = 1f - MathF.Exp(-MathF.Pow(h / plume.Wind.Z, 1.5f));
        var fade = MathF.Exp(-h / plume.Look.Z) * Math.Clamp((life - age) / (0.3f * life), 0f, 1f);
        return thin * seen * fade * MathF.Exp(-r2 * 1.8f);
    }

    /// <summary>Lampes calculées une à une dans l'air : lampadaires (cône vers le bas) et lampes de mur de la ruelle (demi-espace).</summary>
    internal static AirLamp[] Lamps(VilleLayout layout)
    {
        var lamps = new List<AirLamp>();
        for (var i = 0; i < layout.Lamps.Count; i++)
        {
            // La même source que l'éclairage de la rue : place sous la vasque, intensité et âge du mât.
            var lamp = layout.Lamps[i];
            var power = VilleLightList.LampIntensity * VilleLightList.LampAge(i);
            lamps.Add(new AirLamp(new Vector4(lamp.Head - new Vector3(0f, VilleLightList.LampDrop, 0f), 0f), new Vector4(lamp.Color * power, AirReach)));
        }

        // Ruelle : seules les lampes murales sous cage (VilleAlleyLight.Lamp). Les enseignes et l'imposte restent dans la grille : le halo
        // d'un tube appartient au module des enseignes.
        foreach (var light in VilleAlley.Lights)
        {
            var fromNorth = MathF.Abs(light.Position.Z - VilleAlley.ZMin);
            var fromSouth = MathF.Abs(VilleAlley.ZMax - light.Position.Z);
            if (!light.Lamp)
            {
                continue;
            }

            var away = fromNorth < fromSouth ? 1f : -1f;
            lamps.Add(new AirLamp(new Vector4(light.Position - new Vector3(0f, 0f, away * 0.15f), away), new Vector4(light.Color * light.Intensity * 0.8f, AirReach * 0.6f)));
        }

        return [.. lamps];
    }

    // Module2 : x = première lampe de la ruelle dans le tampon des lampes, y = part des sources du tampon, z = part de l'historique,
    // w = part des faces lumineuses et des vitrines.
    // Module3 : taille de l'image de la marche (largeur, hauteur), diffusion par la pluie, part des faces lumineuses et des vitrines dans celle-ci.
    private void SetConstants(VilleFrame frame, Vector4 volume = default, Vector4 rain = default)
    {
        var drift = Drift(frame.Constants.Time);
        frame.SetModuleConstants(
            new Vector4(drift.X, 0f, drift.Y, _lampCount),
            new Vector4(MistDensity, GridScale, LampScale, frame.Light ? 0f : Grain),
            volume,
            rain);
    }

    /// <summary>Taille de l'image de la marche dans l'air pour une image de la taille donnée.</summary>
    internal static RenderSize MarchSize(RenderSize size) => new(
        Math.Max(1, (int)MathF.Round(size.Width * MarchScale)),
        Math.Max(1, (int)MathF.Round(size.Height * MarchScale)));

    private static void DrawMarchInBands(ICommandList cmd, RenderSize march, int bands)
    {
        for (var i = 0; i < bands; i++)
        {
            cmd.SetScissor(0, march.Height * i / bands, march.Width, march.Height * (i + 1) / bands);
            cmd.Draw(3);
            if (i < bands - 1)
            {
                cmd.Flush();
            }
        }

        cmd.SetScissor(0, 0, march.Width, march.Height);
    }

    /// <summary>
    /// Lumière reçue par l'air, case par case : vitrines, enseignes, distributeurs, feux, lanternes, lumières de la ruelle. Comme une lumière
    /// ponctuelle par face éclairée, intensité = luminance × surface, coupée par les murs de la ruelle. Les lampadaires n'y sont pas :
    /// le shader les calcule le long du rayon. alleyOnly : les seules lumières de la ruelle, absentes du tampon des lumières, pour la
    /// lumière volumique qui prend toutes les autres dans ce tampon.
    /// </summary>
    internal static Vector3[] GridCells(VilleLayout layout, bool alleyOnly = false)
    {
        var cells = new Vector3[GridZCount * GridYCount * GridXCount];
        foreach (var light in VilleAlley.Lights)
        {
            AddLight(cells, light.Position, light.Color * (light.Intensity * 0.6f), light.Radius, Vector3.Zero, light.Inside ? 1 : 0);
        }

        if (alleyOnly)
        {
            return cells;
        }

        foreach (var shop in layout.Shops)
        {
            // Une vitrine de largeur nulle ou négative (vu en mode léger près de la ruelle) n'éclaire rien.
            if (shop.Open && shop.Size.X > 0f && shop.Size.Y > 0f)
            {
                var area = shop.Size.X * shop.Size.Y;
                AddLight(cells, shop.Center + (shop.Normal * 0.6f), shop.Color * (1.6f * area), 14f, shop.Normal, -1);
            }
        }

        // Enseignes : la même règle que leurs lumières (éteinte, rien ; néon, la teinte de ses tubes).
        foreach (var (sign, tint, scale) in VilleLightList.LitSigns(layout))
        {
            var color = tint * (3f * sign.Size.X * sign.Size.Y * scale);
            if (sign.Across)
            {
                AddLight(cells, sign.Center + (Vector3.UnitZ * 0.3f), color, 12f, Vector3.UnitZ, -1);
                AddLight(cells, sign.Center - (Vector3.UnitZ * 0.3f), color, 12f, -Vector3.UnitZ, -1);
            }
            else
            {
                AddLight(cells, sign.Center + (sign.Normal * 0.3f), color, 12f, sign.Normal, -1);
            }
        }

        foreach (var fixture in layout.Fixtures)
        {
            var area = fixture.Kind == 0 ? 0.99f : 0.03f;
            AddLight(cells, fixture.Center + (fixture.Normal * 0.2f), fixture.Color * area, 8f, fixture.Normal, -1);
        }

        foreach (var lantern in layout.Lanterns())
        {
            AddLight(cells, lantern.Center, lantern.Color * 1.2f, 6f, Vector3.Zero, -1);
        }

        return cells;
    }

    /// <summary>
    /// Tuile de bruit pour la brume : r = valeurs tirées au hasard, g = les mêmes décalées de (37, 17). Lue avec le filtrage de la carte,
    /// elle donne deux couches voisines d'un bruit en 3D en une lecture (ville_atmosphere.hlsl, TileNoise). b = bruit bleu, qui décale la
    /// marche d'un pixel à l'autre (MarchJitter). Même tirage à chaque lancement.
    /// </summary>
    internal static byte[] NoiseTile()
    {
        const int Size = 256;
        var random = new Random(20261103);
        var values = new byte[Size * Size];
        random.NextBytes(values);
        var blue = VilleBlueNoise.Create();
        var pixels = new byte[Size * Size * 4];
        for (var z = 0; z < Size; z++)
        {
            for (var x = 0; x < Size; x++)
            {
                var i = ((z * Size) + x) * 4;
                pixels[i] = values[(z * Size) + x];
                pixels[i + 1] = values[(((z + 17) & (Size - 1)) * Size) + ((x + 37) & (Size - 1))];
                pixels[i + 2] = blue[((z % VilleBlueNoise.Size) * VilleBlueNoise.Size) + (x % VilleBlueNoise.Size)];
                pixels[i + 3] = 255;
            }
        }

        return pixels;
    }

    private static ITexture CreateNoiseTile(IGpuDevice device)
    {
        var texture = device.CreateTexture(TextureDesc.Image(256, 256, PixelFormat.Rgba8Unorm, "Ville : bruit de la brume"));
        device.UploadTexture(texture, 0, NoiseTile(), 256 * 4);
        return texture;
    }

    private static ITexture CreateGrid(IGpuDevice device, Vector3[] cells, string name)
    {
        var width = GridZCount;
        var height = GridYCount * (GridXCount + 1);
        var pixels = new Half[width * height * 4];
        for (var slice = 0; slice < GridYCount; slice++)
        {
            for (var x = 0; x < GridXCount; x++)
            {
                var row = (slice * (GridXCount + 1)) + x;
                for (var z = 0; z < GridZCount; z++)
                {
                    var cell = cells[(((slice * GridXCount) + x) * GridZCount) + z];
                    var i = ((row * width) + z) * 4;
                    pixels[i] = (Half)cell.X;
                    pixels[i + 1] = (Half)cell.Y;
                    pixels[i + 2] = (Half)cell.Z;
                    pixels[i + 3] = (Half)1f;
                }
            }
        }

        var texture = device.CreateTexture(TextureDesc.Image(width, height, PixelFormat.Rgba16Float, name));
        device.UploadTexture(texture, 0, MemoryMarshal.AsBytes(pixels.AsSpan()), width * 8);
        return texture;
    }

    // alley : -1 lumière de la rue (elle n'entre dans la ruelle que par l'ouverture), 0 lumière de la ruelle vue de la rue, 1 dans la ruelle.
    private static void AddLight(Vector3[] cells, Vector3 position, Vector3 color, float radius, Vector3 facing, int alley)
    {
        var firstZ = Math.Max(0, (int)MathF.Floor((position.Z - radius - GridZMin) / GridZStep));
        var lastZ = Math.Min(GridZCount - 1, (int)MathF.Ceiling((position.Z + radius - GridZMin) / GridZStep));
        var squared = radius * radius;
        for (var slice = 0; slice < GridYCount; slice++)
        {
            for (var xIndex = 0; xIndex < GridXCount; xIndex++)
            {
                for (var zIndex = firstZ; zIndex <= lastZ; zIndex++)
                {
                    var point = new Vector3(GridXMin + (xIndex * GridXStep), slice * GridYStep, GridZMin + (zIndex * GridZStep));
                    var walls = Walls(point, position, alley);
                    var toPoint = point - position;
                    var d2 = toPoint.LengthSquared();
                    if (walls <= 0f || d2 >= squared)
                    {
                        continue;
                    }

                    var window = 1f - (d2 / squared);
                    var shape = 1f;
                    if (facing != Vector3.Zero)
                    {
                        // Une face éclairée rayonne surtout devant elle, un peu sur les côtés (verre dépoli, bords du caisson).
                        shape = 0.15f + (0.85f * MathF.Max(0f, Vector3.Dot(facing, toPoint) / MathF.Max(MathF.Sqrt(d2), 0.001f)));
                    }

                    cells[(((slice * GridXCount) + xIndex) * GridZCount) + zIndex] += color * (window * window * shape * walls / (d2 + 1f));
                }
            }
        }
    }

    // Part d'une lumière qui atteint un point de l'air, d'après les façades et les murs de la ruelle.
    private static float Walls(Vector3 point, Vector3 light, int alley)
    {
        const float Margin = 0.5f;
        var inAlley = point.Z > VilleAlley.ZMin - Margin && point.Z < VilleAlley.ZMax + Margin;
        var facade = VilleLayout.FacadeX;
        if (alley > 0)
        {
            return inAlley && point.X > facade - 1f ? 1f : 0f;
        }

        if (MathF.Abs(point.X) > facade && !inAlley)
        {
            // Dans un immeuble, sauf aux rues transversales, où la lumière de la rue s'éteint en quelques mètres.
            return CrossStreet(point.Z) ? 1f - Math.Clamp((MathF.Abs(point.X) - facade) / 6f, 0f, 1f) : 0f;
        }

        if (inAlley && point.X > facade)
        {
            return 1f - Math.Clamp((point.X - facade) / 3f, 0f, 1f);
        }

        // Une lumière d'un côté de la rue n'éclaire pas l'air derrière la façade d'en face : déjà réglé ci-dessus. Celle d'un trottoir
        // éclaire toute la rue.
        return light.X * point.X < 0f && MathF.Abs(light.X) > facade ? 0f : 1f;
    }

    private static bool CrossStreet(float z)
    {
        foreach (var c in VilleLayout.CrossStreets)
        {
            if (MathF.Abs(z - c) < 8f)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Une lampe dans l'air : position et genre (0 lampadaire, ±1 lampe de mur tournée vers ±z), couleur × intensité et portée.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct AirLamp(Vector4 PositionKind, Vector4 ColorRange);

    /// <summary>
    /// Un panache de vapeur, fixé au chargement : ce qui le porte, bouche et son rayon (m), jet de sortie (m/s) et son amortissement (s),
    /// densité à la bouche (par m), vitesse de montée (m/s), hauteur de dissipation (m), tirage, élargissement par mètre de montée, part du
    /// vent à la bouche, âge le plus grand (s), force des bouffées (0 à 1), hauteur où la vapeur se condense et devient visible (m), et si elle
    /// fuit en filets par le joint d'une plaque au lieu de sortir par toute la bouche.
    /// </summary>
    internal readonly record struct AirPlumeSource(
        string What, Vector3 Mouth, float Radius, Vector3 Push, float PushTime, float Density, float Rise, float FadeHeight, float Seed,
        float Widening, float Shelter, float Life, float Puffs, float Condensing, bool Leaks);

    /// <summary>Un panache pour la carte (Plume dans ville_atmosphere.hlsl, même ordre) : huit float4.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct AirPlume(Vector4 Source, Vector4 Push, Vector4 Look, Vector4 Spread, Vector4 Wind, Vector4 Low, Vector4 High, Vector4 Key)
    {
        public const int Size = 128;
    }
}
