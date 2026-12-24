using System.Numerics;
using System.Runtime.InteropServices;
using Maus.Bench.Gpu;
using Maus.Bench.Render;

namespace Maus.Bench.Scenes.Ville;

/// <summary>
/// Enseignes et néons : textes inventés et génériques (français, japonais, anglais simples), aucune marque réelle. Caissons
/// rétroéclairés et panneaux de néon, à plat ou en drapeau, tirés de <see cref="VilleLayout.Signs"/> par <see cref="VilleSignDesign"/>.
/// De près, les tubes sont en relief (verre, électrodes, raccords peints en noir) ; plus loin, le shader les peint d'après la même
/// carte de distance (<see cref="VilleSignFont"/>). Le halo des tubes dans l'air mouillé se dessine après l'anticrénelage.
/// </summary>
internal sealed class VilleSigns : IVilleModule, IVilleOpaque, IVilleMirrored, IVilleShadowCaster, IVilleOverlay, IVilleTraced
{
    /// <summary>Jusqu'où les tubes restent en relief : le shader commence à les peindre à 28 m, et les peint seuls au-delà.</summary>
    public const float NearDistance = 40f;

    /// <summary>Parties d'une enseigne : même numéros que SIGN_ dans ville_signs.hlsl.</summary>
    internal const int PartFace = 0;
    internal const int PartFrame = 1;
    internal const int PartTube = 2;
    internal const int PartDark = 3;
    internal const int PartIron = 4;

    /// <summary>Sources de tube : 0 à 15 les signes du texte, 16 à 31 ceux de la petite ligne, 40 le cadre.</summary>
    internal const int SourceSub = 16;
    internal const int SourceBorder = 40;

    private const float Chunk = 24f;

    private VilleKitBatch? _kit;
    private VilleKitPipelines? _pipelines;
    private VilleMaterialBank? _bank;
    private IBuffer? _signs;
    private IBuffer? _halos;
    private ITexture? _glyphs;
    private IPipeline? _halo;
    private int _haloCount;

    public string Name => "enseignes";

    public IEnumerable<VilleKitBatch> TracedBatches => _kit is null ? [] : [_kit];

    public void Load(VilleLoad load)
    {
        var device = load.Device;
        _bank = VilleMaterialBank.Acquire(load);
        _pipelines = new VilleKitPipelines(load, "Ville : enseignes", "ville_signs.hlsl");
        var designs = VilleSignDesign.For(load.Layout);
        _kit = Build(designs, load.Light);
        _kit.Build(device, "Ville : enseignes");

        var gpu = designs.Select(d => d.ToGpu()).ToArray();
        _signs = device.CreateBuffer(new BufferDesc(gpu.Length * (long)VilleSignGpu.Stride, BufferUsage.Structured, VilleSignGpu.Stride, "Ville : enseignes, textes"), MemoryMarshal.AsBytes(gpu.AsSpan()));
        var halos = Halos(designs);
        _haloCount = halos.Length;
        _halos = device.CreateBuffer(new BufferDesc(Math.Max(1, halos.Length) * 32L, BufferUsage.Structured, 32, "Ville : enseignes, halos"), MemoryMarshal.AsBytes(halos.AsSpan()));
        _halo = device.CreatePipeline(VilleLoad.Overlay("Ville : halo des tubes", load.Shader("ville_signs.hlsl", "HaloVS", "vs_5_0"), load.Shader("ville_signs.hlsl", "HaloPS", "ps_5_0"), [], BlendMode.Additive));

        _glyphs = VilleSignFont.CreateTexture(device, "Ville : enseignes, signes");
    }

    /// <summary>Toute la géométrie des enseignes, sans la carte.</summary>
    internal static VilleKitBatch Build(VilleSignDesign[] designs, bool light)
    {
        var kit = new VilleKitBatch(light ? 0f : NearDistance, light ? 90f : 160f) { Surface = VilleRaySurface.Sign };
        foreach (var chunk in designs.Select((design, index) => (Design: design, Index: index)).GroupBy(d => (int)MathF.Floor(d.Design.Slot.Center.Z / Chunk)).OrderBy(g => g.Key))
        {
            var signs = chunk.ToArray();
            var near = kit.Mesh(b => Array.ForEach(signs, s => new SignBuilder(b, s.Design, s.Index).Near()));
            var mid = kit.Mesh(b => Array.ForEach(signs, s => new SignBuilder(b, s.Design, s.Index).Mid()));
            var far = kit.Mesh(b => Array.ForEach(signs, s => new SignBuilder(b, s.Design, s.Index).Far()));
            var kind = kit.Kind(near, mid, far, casts: true);
            var min = new Vector3(float.MaxValue);
            var max = new Vector3(float.MinValue);
            foreach (var (design, _) in signs)
            {
                var half = design.Slot.HalfExtents(0.3f) + new Vector3(0.3f);
                min = Vector3.Min(min, design.Slot.Center - half);
                max = Vector3.Max(max, design.Slot.Center + half);
            }

            kit.Add(kind, kit.Group(min, max), VilleInstance.World(default, default, default));
        }

        return kit;
    }

    /// <summary>Numéro de matière d'une partie : la partie, la source de tube et l'enseigne, dans un seul nombre exact en float.</summary>
    internal static float Material(int part, int source, int sign) => part + (8 * source) + (512 * sign);

    public void DrawOpaque(VilleFrame frame) => Draw(frame, _pipelines!.Opaque, frame.Constants, VilleKitView.Camera, 0f);

    public void DrawMirrored(VilleFrame frame) => Draw(frame, _pipelines!.Mirrored, frame.MirrorConstants, VilleKitView.Mirror, 1f);

    public void DrawShadow(VilleFrame frame)
    {
        frame.Commands.SetPipeline(_pipelines!.Shadow);
        _kit!.Draw(frame, frame.Constants, VilleKitView.Shadow);
    }

    /// <summary>Halo des tubes dans l'air mouillé : un disque tourné vers la caméra par enseigne allumée, testé contre la profondeur.</summary>
    public void DrawOverlay(VilleFrame frame, ITexture target)
    {
        if (_haloCount == 0)
        {
            return;
        }

        var cmd = frame.Commands;
        cmd.SetPipeline(_halo!);
        frame.SetModuleConstants();
        cmd.SetBuffer(0, _halos);
        cmd.Draw(6, _haloCount);
        cmd.SetBuffer(0, null);
    }

    public void Dispose()
    {
        if (_kit is { } kit)
        {
            VilleKitStats.Report(Name, kit);
            kit.Dispose();
        }

        _pipelines?.Dispose();
        _bank?.Dispose();
        _signs?.Dispose();
        _halos?.Dispose();
        _glyphs?.Dispose();
        _halo?.Dispose();
    }

    /// <summary>Halo de chaque enseigne allumée : centre et rayon, couleur et tirage (pour le clignotement).</summary>
    internal static VilleSignHalo[] Halos(VilleSignDesign[] designs)
    {
        var halos = new List<VilleSignHalo>();
        foreach (var design in designs.Where(d => d.Lit))
        {
            var size = design.FaceSize;
            var neon = design.Kind == VilleSignKind.Neon;

            // Part de la face couverte de lumière : peu pour des tubes, presque tout pour un caisson.
            var strength = neon ? 0.045f * design.InkPower : 0.06f * design.GroundLuminance;
            var color = neon ? Gas(design.Ink) : design.Ground;
            var radius = (0.5f * MathF.Max(size.X, size.Y)) + 0.6f;
            halos.Add(new VilleSignHalo(new Vector4(design.Slot.Center, radius), new Vector4(color * strength, design.Seed)));
        }

        return [.. halos];
    }

    private static Vector3 Gas(Vector3 color) => new(MathF.Pow(color.X, 1.3f), MathF.Pow(color.Y, 1.3f), MathF.Pow(color.Z, 1.3f));

    private void Draw(VilleFrame frame, IPipeline pipeline, in FrameConstants camera, VilleKitView view, float mirror)
    {
        var cmd = frame.Commands;
        cmd.SetPipeline(pipeline);
        frame.SetModuleConstants(new Vector4(mirror, NearDistance, 0f, 0f));
        _bank!.Bind(cmd);
        cmd.SetBuffer(0, _signs);
        cmd.SetTexture(1, _glyphs);
        _kit!.Draw(frame, camera, view);
    }

    /// <summary>
    /// Géométrie d'une enseigne. Repère d'une face : u vers la droite de qui la regarde, v vers le haut, d vers la rue (ou vers la
    /// caméra pour une face d'enseigne en drapeau) ; (0, 0) au coin bas gauche de la face.
    /// </summary>
    private sealed class SignBuilder(VilleMeshBuilder b, VilleSignDesign design, int index)
    {
        private readonly VilleSignSlot _slot = design.Slot;
        private readonly Vector2 _size = design.FaceSize;
        private readonly float _side = MathF.Sign(design.Slot.Center.X);

        private bool Neon => design.Kind == VilleSignKind.Neon;

        public void Far() => Body(false);

        public void Mid()
        {
            Body(true);
            Brackets(false);
        }

        public void Near()
        {
            Body(true);
            Brackets(true);
            if (Neon)
            {
                foreach (var face in Faces())
                {
                    Tubes(face);
                }
            }
            else
            {
                foreach (var face in Faces())
                {
                    Lip(face);
                }
            }
        }

        // Faces visibles : une à plat, deux en drapeau.
        private IEnumerable<Face> Faces()
        {
            if (!_slot.Across)
            {
                var n = _slot.Normal;
                var front = new Vector3(_side * VilleLayout.FacadeX, _slot.Center.Y, _slot.Center.Z) + (n * design.Depth);
                yield return Face.At(front, n, _size);
                yield break;
            }

            foreach (var n in new[] { -Vector3.UnitZ, Vector3.UnitZ })
            {
                yield return Face.At(_slot.Center + (n * design.Depth / 2f), n, _size);
            }
        }

        // Le corps : caisson ou panneau, ses faces peintes par le shader, un chapeau qui écarte la pluie.
        private void Body(bool cap)
        {
            var frame = Material(PartFrame, 0, index);
            var faceMaterial = Material(PartFace, 0, index);
            Vector3 min;
            Vector3 max;
            if (_slot.Across)
            {
                var half = new Vector3(_size.X / 2f, _size.Y / 2f, design.Depth / 2f);
                min = _slot.Center - half;
                max = _slot.Center + half;
                b.Box(min, max, frame, BoxOmit.Front | BoxOmit.Back);
            }
            else
            {
                var wall = _side * VilleLayout.FacadeX;
                var front = wall - (_side * design.Depth);
                min = new Vector3(MathF.Min(wall, front), _slot.Center.Y - (_size.Y / 2f), _slot.Center.Z - (_size.X / 2f));
                max = new Vector3(MathF.Max(wall, front), _slot.Center.Y + (_size.Y / 2f), _slot.Center.Z + (_size.X / 2f));
                b.Box(min, max, frame, BoxOmit.Sides);
            }

            foreach (var face in Faces())
            {
                b.Quad(face.At(0f, 0f, 0f), face.At(_size.X, 0f, 0f), face.At(_size.X, _size.Y, 0f), face.At(0f, _size.Y, 0f), face.N, faceMaterial, Vector2.Zero, _size);
            }

            if (cap && !Neon)
            {
                // Chapeau de tôle un peu plus large que le caisson.
                var grow = new Vector3(0.02f, 0f, 0.02f);
                b.Box(new Vector3(min.X, max.Y, min.Z) - grow, new Vector3(max.X, max.Y + 0.025f, max.Z) + grow, frame);
            }
        }

        // Bord du caisson qui tient le plastique : quatre profilés en saillie.
        private void Lip(Face face)
        {
            const float width = 0.035f;
            const float rise = 0.012f;
            var frame = Material(PartFrame, 0, index);
            FaceBox(face, 0f, _size.X, 0f, width, rise, frame);
            FaceBox(face, 0f, _size.X, _size.Y - width, _size.Y, rise, frame);
            FaceBox(face, 0f, width, width, _size.Y - width, rise, frame);
            FaceBox(face, _size.X - width, _size.X, width, _size.Y - width, rise, frame);
        }

        private void FaceBox(Face face, float u0, float u1, float v0, float v1, float rise, float material)
        {
            var a = face.At(u0, v0, -0.002f);
            var c = face.At(u1, v1, rise);
            b.Box(Vector3.Min(a, c), Vector3.Max(a, c), material);
        }

        // Une enseigne en drapeau tient au mur par deux bras d'acier, une platine et une gaine de câble.
        private void Brackets(bool detailed)
        {
            if (!_slot.Across)
            {
                return;
            }

            var iron = Material(PartIron, 0, index);
            var wall = _side * VilleLayout.FacadeX;
            var inner = _slot.Center.X + (_side * _size.X / 2f);
            var z = _slot.Center.Z;
            foreach (var y in new[] { _slot.Center.Y + (_size.Y / 2f) - 0.12f, _slot.Center.Y - (_size.Y / 2f) + 0.12f })
            {
                b.Bar(new Vector3(wall, y, z), new Vector3(inner - (_side * 0.06f), y, z), 0.018f, iron);
                if (detailed)
                {
                    var plateX = wall - (_side * 0.012f);
                    b.Box(new Vector3(MathF.Min(wall, plateX), y - 0.1f, z - 0.07f), new Vector3(MathF.Max(wall, plateX), y + 0.1f, z + 0.07f), iron);
                }
            }

            if (detailed)
            {
                // Gaine de câble, du bas du caisson au mur.
                var y0 = _slot.Center.Y - (_size.Y / 2f) + 0.3f;
                b.Tube(new Vector3(inner - (_side * 0.02f), y0, z + 0.03f), new Vector3(wall, y0 - 0.25f, z + 0.03f), 0.011f, 0.011f, 6, Material(PartDark, 0, index), caps: true);
            }
        }

        // Tubes de néon en relief : le texte, la petite ligne, le cadre ; électrodes gainées de noir qui passent derrière le panneau, supports de verre.
        private void Tubes(Face face)
        {
            var radius = design.Stroke;
            var standoff = 0.03f + (radius * 2f);
            Line(face, design.Main, 0, radius, standoff);
            Line(face, design.Sub, SourceSub, MathF.Min(radius, 0.0045f), standoff);
            if (design.Border > 0f)
            {
                var inset = design.Border;
                Vector2[] frame =
                [
                    new(inset, inset), new(_size.X - inset, inset), new(_size.X - inset, _size.Y - inset), new(inset, _size.Y - inset), new(inset, inset),
                ];
                Polyline(face, frame, SourceBorder, MathF.Min(radius, 0.005f), standoff);
            }
        }

        private void Line(Face face, VilleSignLine line, int source, float radius, float standoff)
        {
            for (var i = 0; i < line.Text.Length; i++)
            {
                var code = VilleSignFont.Code(line.Text[i], line.Vertical);
                var strokes = VilleSignFont.Strokes(code);
                if (strokes.Count == 0)
                {
                    continue;
                }

                var center = line.CellCenter(i);
                var slant = source == 0 ? design.Slant : 0f;
                var points = strokes.Select(s => s.Select(p => ToFace(p, center, line.Cell, slant)).ToArray()).ToArray();
                foreach (var polyline in points)
                {
                    Polyline(face, polyline, source + i, radius, standoff);
                }
            }
        }

        // Inclinaison : le texte principal seulement, comme dans le shader.
        private static Vector2 ToFace(Vector2 cell, Vector2 center, float size, float slant)
        {
            var local = (cell - new Vector2(0.5f)) * size;
            return center + new Vector2(local.X + (local.Y * slant), local.Y);
        }

        private void Polyline(Face face, Vector2[] points, int source, float radius, float standoff)
        {
            var glass = Material(PartTube, source, index);
            var dark = Material(PartDark, 0, index);
            var travelled = 0f;
            for (var k = 0; k + 1 < points.Length; k++)
            {
                var a = points[k];
                var c = points[k + 1];
                var along = Vector2.Normalize(c - a);
                if (!float.IsFinite(along.X))
                {
                    continue;
                }

                // Chaque segment déborde un peu : les coudes restent fermés.
                var a3 = face.At(a.X - (along.X * radius * 0.7f), a.Y - (along.Y * radius * 0.7f), standoff);
                var c3 = face.At(c.X + (along.X * radius * 0.7f), c.Y + (along.Y * radius * 0.7f), standoff);
                b.Tube(a3, c3, radius, radius, 6, glass);

                // Supports de verre, tous les 30 cm environ.
                var length = Vector2.Distance(a, c);
                for (var t = 0.3f - travelled; t < length; t += 0.3f)
                {
                    var p = Vector2.Lerp(a, c, t / length);
                    b.Tube(face.At(p.X, p.Y, standoff - radius), face.At(p.X, p.Y, 0f), 0.0025f, 0.004f, 4, dark);
                }

                travelled = (travelled + length) % 0.3f;
            }

            // Électrodes : les deux bouts plongent dans le panneau, gainés de noir.
            foreach (var end in new[] { points[0], points[^1] })
            {
                b.Tube(face.At(end.X, end.Y, standoff), face.At(end.X, end.Y, -0.01f), radius * 1.25f, radius * 1.25f, 6, dark, caps: true);
            }
        }
    }

    /// <summary>Repère d'une face : coin bas gauche, axes droite, haut, normale.</summary>
    private readonly record struct Face(Vector3 Origin, Vector3 R, Vector3 N)
    {
        public static Face At(Vector3 center, Vector3 n, Vector2 size)
        {
            var r = Vector3.Cross(-n, Vector3.UnitY);
            return new Face(center - (r * size.X / 2f) - (Vector3.UnitY * size.Y / 2f), r, n);
        }

        public Vector3 At(float u, float v, float d) => Origin + (R * u) + (Vector3.UnitY * v) + (N * d);
    }
}

/// <summary>Halo d'une enseigne : centre (xyz) et rayon (w), couleur déjà à l'échelle (rgb) et tirage (w).</summary>
[StructLayout(LayoutKind.Sequential)]
internal readonly record struct VilleSignHalo(Vector4 CenterRadius, Vector4 ColorSeed);
