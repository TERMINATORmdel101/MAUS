// Benchmark MAUS, ville : ciel de nuit, brume éclairée, halos des lampes dans l'air humide (module VilleAtmosphere).
// Un seul shader pour l'image (passe 7) et pour l'image dans le sol (passe 3 bis). Dans le sol, la caméra est symétrique, sous le sol
// (CameraPos.y < 0) : la brume n'y compte que le trajet du sol à l'objet ; la passe 7 ajoute ensuite celui de la caméra au sol, une
// seule fois. Sortie prémultipliée : lumière diffusée par la brume, et part de la scène qu'elle cache.
// Lumière volumique (passe 7, hors mode léger) : MarchPS en demi-résolution (VilleAtmosphere.MarchScale), éclairée par le tampon des
// lumières (t9 à t13, lecture seule), SettlePS (historique), ComposePS (pose en pleine résolution). ResolvePS reste pour l'image dans le
// sol et le mode léger.
#include "ville_common.hlsli"
#include "ville_lights.hlsli"

// Module0 : xyz = dérive de la brume (intégrale du vent), w = nombre de lampes.
// Module1 : x = extinction au sol (par mètre), y = part de la grille, z = part des lampes, w = force du grain lointain.
// Module2 (lumière volumique) : x = première lampe de la ruelle dans Lamps, y = part des sources du tampon, z = part de l'historique,
// w = part des faces lumineuses et des vitrines devant celle des lampadaires.
// Module3 (lumière volumique) : xy = taille de l'image de la marche, z = diffusion par la pluie (par mètre), w = part des faces
// lumineuses et des vitrines dans la lumière de la pluie.

struct AirLamp
{
    float4 PositionKind;    // xyz = source, w = 0 lampadaire (cône vers le bas), ±1 lampe de mur tournée vers ±z
    float4 ColorRange;      // rgb = couleur × intensité, w = portée dans l'air
};

// Panache de vapeur (VilleAtmosphere.AirPlume, même ordre), posé sur une bouche réelle : plaque d'égout, avaloir, climatiseur, fenêtre
// de cuisine. Wind, Low et High sont refaits à chaque image d'après le temps seul.
struct Plume
{
    float4 Source;   // xyz = bouche, w = rayon à la bouche (m)
    float4 Push;     // xyz = vitesse de sortie (m/s), w = temps d'amortissement de ce jet (s)
    float4 Look;     // x = densité à la bouche (par m), y = vitesse de montée (m/s), z = hauteur de dissipation (m), w = tirage
    float4 Spread;   // x = élargissement par mètre de montée, y = part du vent à la bouche, z = âge le plus grand (s), w = force des bouffées
    float4 Wind;     // xy = vent dans le plan du sol (x, z), m/s, z = hauteur où la vapeur se condense (m), w = 1 si elle fuit par un joint
    float4 Low;      // boîte où le panache peut être : coin bas ; w = durée écoulée depuis l'image précédente (s)
    float4 High;     // coin haut
    float4 Key;      // xyz = d'où vient l'essentiel de la lumière, w = part de cette lumière-là (0 : elle vient de partout)
};

StructuredBuffer<AirLamp> Lamps : register(t0);
Texture2D<float4> AirGrid : register(t1);
Texture2D<float4> NoiseTile : register(t2);
Texture2D<float4> MarchImage : register(t3);
Texture2D<float4> History : register(t4);
StructuredBuffer<Plume> Plumes : register(t5);
Texture2D<float4> SteamImage : register(t6);   // vapeur vue par la marche : xy = son mouvement à l'écran × sa part du regard, z = cette part

// Grille de lumière dans l'air : mêmes valeurs que VilleAtmosphere.Grid* en C#.
static const float GridXMin = -8.0;
static const float GridXStep = 1.0;
static const float GridXCount = 41.0;
static const float GridYStep = 1.5;
static const float GridYCount = 15.0;
static const float GridZMin = -60.0;
static const float GridZStep = 2.0;
static const float GridZCount = 291.0;
static const float GridHeight = 630.0;   // GridYCount * (GridXCount + 1)

// Façades, ruelle et rues transversales (VilleLayout, VilleAlley).
static const float FacadeX = 8.0;
static const float AlleyZMin = 119.1;
static const float AlleyZMax = 123.45;

// Distance donnée au ciel, et hauteur des nuages bas, éclairés par-dessous.
static const float SkyDistance = 700.0;
static const float CloudBase = 300.0;

// Lumière de la ville renvoyée par les nuages bas, plus claire près des toits (échelle de PLAN.md : 0,01 à 0,08). Sous la pluie, le
// plafond de nuages prend la lumière des rues : brun-mauve sombre, jamais noir d'encre, pour que les arêtes des toits se lisent en
// sombre dessus. Les nuages y font des masses plus claires et des trouées.
static const float3 SkyHorizon = float3(0.050, 0.044, 0.050);
static const float3 SkyZenith = float3(0.021, 0.019, 0.025);
static const float3 CityGlow = float3(0.048, 0.026, 0.030);

// Lumière diffuse de l'air, plus sombre que le ciel peint (SkyHorizon) : un ciel plus clair ne doit pas rendre la brume laiteuse.
static const float3 AirSky = float3(0.033, 0.035, 0.044);

// Brume vivante, en part de la brume de fond au sol : nappes basses au ras du sol, écharpes à mi-hauteur, surplus dans la ruelle
// (réglé à 0). Réglées sur capture.
static const float MistClumpFloor = 0.05;
static const float MistClumpRange = 0.9;
static const float MistSheetForce = 5.0;
static const float MistScarfForce = 1.6;
static const float MistAlleyExtra = 0.0;

// Densité de la brume selon la hauteur : elle s'allège en montant, et une nappe basse monte du sol mouillé.
float MistProfile(float y)
{
    float h = max(y, 0.0);
    return exp(-h / 32.0) * (1.0 + 0.5 * exp(-h / 1.4));
}

// Décalage de la marche d'un pixel : bruit bleu, avancé du nombre d'or à chaque image. L'historique en fait une moyenne presque juste en
// quelques images, et ce qui en reste est un grain fin. L'ancien (InterleavedNoise) laissait des hachures en biais dans l'air des lampes de
// la ruelle et devant ses murs.
float MarchJitter(int2 pixel)
{
    return frac(NoiseTile.Load(int3(pixel & 255, 0)).b * (255.0 / 256.0) + FrameIndex * 0.618034);
}

// Bruit de valeur en 3D, lu dans une tuile de 256 × 256 au lieu de huit tirages : r = une couche, g = la couche du dessus, déjà décalée
// de (37, 17) (VilleAtmosphere.CreateNoiseTile). Une seule lecture filtrée par octave. b : bruit bleu, sans rapport (MarchJitter).
float TileNoise(float3 q)
{
    float3 cell = floor(q);
    float3 f = frac(q);
    f = f * f * (3.0 - 2.0 * f);
    float2 uv = (cell.xz + float2(37.0, 17.0) * cell.y + f.xz + 0.5) / 256.0;
    float2 layers = NoiseTile.SampleLevel(LinearWrap, uv, 0.0).rg;
    return lerp(layers.x, layers.y, f.y);
}

// Amas de brume : deux octaves de bruit, emportées par le vent. Jamais un voile lisse : des trouées presque claires entre des amas
// plus épais. Faibles : les nappes et les écharpes portent l'essentiel de la brume proche.
float MistClumps(float3 p)
{
    float3 q = (p + Module0.xyz) * float3(1.0 / 21.0, 1.0 / 7.0, 1.0 / 26.0);
    float n = TileNoise(q) * 0.64 + TileNoise(q * 2.63 + float3(17.3, 5.1, 9.7)) * 0.36;
    return MistClumpFloor + MistClumpRange * smoothstep(0.26, 0.84, n);
}

// Nappes basses : la brume couchée au ras de la chaussée et du trottoir, en plaques inégales, longues dans le sens du vent, qui
// traînent moins vite que lui (frottement du sol) et changent lentement de forme. Leur épaisseur varie d'une plaque à l'autre.
float MistSheets(float3 p)
{
    float h = max(p.y, 0.0);
    if (h > 3.0)
    {
        return 0.0;
    }

    float3 q = (p + Module0.xyz * 0.55) * float3(1.0 / 9.0, 1.0 / 2.5, 1.0 / 5.5) + float3(0.0, Time * 0.035, 0.0);
    float n = TileNoise(q) * 0.62 + TileNoise(q * 2.9 + float3(3.1, 7.7, 1.3)) * 0.38;
    float top = 0.2 + 1.1 * n;
    return MistSheetForce * smoothstep(0.5, 0.74, n) * exp(-h / top) * smoothstep(3.0, 2.0, h);
}

// Écharpes : de minces bandes de brume, longues dans le sens du vent, qui passent à mi-hauteur dans les cônes des lampadaires et devant
// les enseignes. Elles ondulent en hauteur (torsion lente) et vont un peu plus vite que la brume de fond. Elles s'effacent sous les
// têtes des lampadaires : un halo plus fort autour de la lampe referait un cône trop fort.
float MistScarves(float3 p)
{
    if (p.y < 0.6 || p.y > 7.5)
    {
        return 0.0;
    }

    float3 q = (p + Module0.xyz * 1.2) * float3(1.0 / 15.0, 1.0 / 1.7, 1.0 / 6.0) + float3(0.0, Time * 0.02, 0.0);
    q.y += 0.7 * TileNoise(q * float3(0.4, 0.25, 0.4) + float3(11.3, 2.9, 6.1));
    float n = TileNoise(q) * 0.7 + TileNoise(q * 2.4 + float3(9.2, 3.3, 5.8)) * 0.3;
    float envelope = smoothstep(0.6, 2.2, p.y) * (1.0 - smoothstep(4.0, 7.5, p.y));
    return MistScarfForce * smoothstep(0.53, 0.77, n) * envelope;
}

// Plus de brume dans la ruelle, que le vent de la rue ne balaie pas.
float MistPlace(float3 p)
{
    float alley = saturate((p.x - FacadeX) / 2.0) * step(AlleyZMin - 0.5, p.z) * step(p.z, AlleyZMax + 0.5);
    return 1.0 + MistAlleyExtra * alley;
}

float MistDensity(float3 p)
{
    return Module1.x * MistPlace(p) * (MistProfile(p.y) * MistClumps(p) + MistSheets(p) + MistScarves(p));
}

// Lumière diffuse que reçoit la brume : le ciel au-dessus de la rue, moins au fond du canyon que sur les toits.
float3 AmbientAir(float y)
{
    return AirSky * lerp(0.2, 0.5, saturate(y / 24.0));
}

// Lumière des vitrines, enseignes et lumières de la ruelle (grille faite au chargement), interpolée dans les trois directions.
float3 GridLight(float3 p)
{
    float gx = clamp((p.x - GridXMin) / GridXStep, 0.0, GridXCount - 1.0);
    float gy = clamp(p.y / GridYStep, 0.0, GridYCount - 1.0);
    float slice = min(floor(gy), GridYCount - 2.0);
    float u = ((p.z - GridZMin) / GridZStep + 0.5) / GridZCount;
    float v = (slice * (GridXCount + 1.0) + gx + 0.5) / GridHeight;
    float3 low = AirGrid.SampleLevel(LinearClamp, float2(u, v), 0.0).rgb;
    float3 high = AirGrid.SampleLevel(LinearClamp, float2(u, v + (GridXCount + 1.0) / GridHeight), 0.0).rgb;
    float inside = saturate(1.0 - abs(p.z - clamp(p.z, GridZMin, GridZMin + GridZStep * (GridZCount - 1.0))) / 20.0);
    return lerp(low, high, gy - slice) * inside;
}

// Diffusion par les gouttelettes : pic vers l'avant (Henyey-Greenstein, g = 0,85) et une petite part égale dans toutes les directions.
// Le halo se serre autour de la lampe vue de face ; vu de côté, le cône reste sombre entre deux mâts.
float Phase(float cosAngle)
{
    const float g = 0.85;
    float d = max(1.0 + g * g - 2.0 * g * cosAngle, 1e-4);
    float hg = (1.0 - g * g) / (4.0 * PI * d * sqrt(d));
    return lerp(1.0 / (4.0 * PI), hg, 0.82);
}

// Ciel couvert, éclairé par-dessous : nuages bas qui défilent avec le vent, trouées plus sombres, horizon plus clair.
float3 NightSky(float3 origin, float3 direction)
{
    float up = saturate(direction.y);
    float3 sky = lerp(SkyHorizon, SkyZenith, pow(up, 0.5)) + CityGlow * exp(-up * 7.0);
    if (direction.y > 0.015)
    {
        float travel = (CloudBase - origin.y) / direction.y;
        float2 at = origin.xz + direction.xz * travel + Module0.xz * 4.0;
        float3 q = float3(at / 230.0, Time * 0.006);
        float clouds = 0.5 + 1.6 * Fbm(q, Light ? 3 : 5);
        float fine = GradientNoise(float3(at / 55.0, Time * 0.02 + 3.0));
        float body = saturate(clouds + fine * 0.25);

        // Les nuages lointains se fondent : le contraste baisse vers l'horizon.
        float contrast = saturate(direction.y * 3.0);
        sky *= lerp(1.0, 0.3 + 1.6 * body * body, contrast);
    }

    return sky;
}

// Coupe [ta, tb] à la tranche où la lumière d'une lampe se trouve : la rue pour un lampadaire, la ruelle pour une lampe de mur.
void ClipToRoom(float kind, float3 origin, float3 direction, inout float ta, inout float tb)
{
    float xMin = kind == 0.0 ? -FacadeX - 0.3 : FacadeX - 0.5;
    float xMax = kind == 0.0 ? FacadeX + 0.3 : 40.0;
    if (abs(direction.x) > 1e-5)
    {
        float t0 = (xMin - origin.x) / direction.x;
        float t1 = (xMax - origin.x) / direction.x;
        ta = max(ta, min(t0, t1));
        tb = min(tb, max(t0, t1));
    }
    else if (origin.x < xMin || origin.x > xMax)
    {
        tb = ta;
    }

    if (kind != 0.0)
    {
        if (abs(direction.z) > 1e-5)
        {
            float t0 = (AlleyZMin - origin.z) / direction.z;
            float t1 = (AlleyZMax - origin.z) / direction.z;
            ta = max(ta, min(t0, t1));
            tb = min(tb, max(t0, t1));
        }
        else if (origin.z < AlleyZMin || origin.z > AlleyZMax)
        {
            tb = ta;
        }
    }
}

// Somme de la lumière d'une lampe le long d'un rayon, sans aucun tirage : ni hachures ni grain. L'angle de diffusion grandit le long du
// rayon, de 0 (la lumière vient droit vers l'œil) à PI, et la loi de diffusion (Phase) a un pic serré en 0 : les points sont réguliers en
// 1 / (angle + LampPeak), donc serrés près du pic et rares ailleurs. Écart moyen avec la somme exacte, calculé sur 6 000 rayons de la rue
// et de la ruelle : 0,3 % avec six points, 0,9 % avec trois ; 14 % avec deux points tirés au hasard.
static const float LampPeak = 0.25;

struct LampPoint
{
    float Along;     // distance sur le rayon (m)
    float Away;      // distance à la lampe (m)
    float Cosine;    // cosinus de l'angle de diffusion
    float Weight;    // poids du point, à diviser par le nombre de points
};

// Bornes du segment [ta, tb] d'un rayon qui passe à h mètres de la lampe, à la distance along.
float2 LampEnds(float ta, float tb, float along, float h)
{
    return 1.0 / (float2(atan2(h, along - ta), atan2(h, along - tb)) + LampPeak);
}

// Point à la part x (0 à 1) de ces bornes.
LampPoint LampAt(float2 ends, float x, float along, float h)
{
    float at = lerp(ends.x, ends.y, x);
    float s;
    float c;
    sincos(1.0 / at - LampPeak, s, c);
    LampPoint q;
    q.Away = h / max(s, 1e-5);
    q.Along = along - q.Away * c;
    q.Cosine = c;
    q.Weight = (ends.x - ends.y) / (at * at * h);
    return q;
}

// Lumière des lampes diffusée le long du segment [0, span], trois points par lampe. La brume n'y a que son profil en hauteur (image dans
// le sol et mode léger).
float3 LampScatter(float3 origin, float3 direction, float span, float sigma, float3 camera)
{
    uint count = (uint)Module0.w;
    float3 sum = 0.0.xxx;
    [loop]
    for (uint i = 0; i < count; i++)
    {
        AirLamp lamp = Lamps[i];
        float3 c = lamp.PositionKind.xyz;
        float kind = lamp.PositionKind.w;

        // Même décision pour tous les pixels : au-delà de 130 m, rien.
        float far = distance(c, camera);
        if (far > 130.0)
        {
            continue;
        }

        // Rayon trop loin de la lampe : rien à calculer. Un lampadaire éclaire par toute sa vasque, large de trente centimètres : un point ferait
        // un pic, comme une seconde ampoule sous la première.
        float reach = lamp.ColorRange.w;
        float along = dot(c - origin, direction);
        float h = distance(origin + direction * along, c);
        h = kind == 0.0 ? sqrt(h * h + 0.15 * 0.15) : max(h, 0.02);
        if (h > reach)
        {
            continue;
        }

        float ta = 0.0;
        float tb = span;
        ClipToRoom(kind, origin, direction, ta, tb);
        if (tb <= ta)
        {
            continue;
        }

        // Loin du rayon, la lampe ne compte plus : fondu sur le dernier tiers de sa portée, sans bord visible.
        float nearRay = saturate((reach - h) / (reach * 0.35));

        float2 ends = LampEnds(ta, tb, along, h);
        float light = 0.0;
        [unroll]
        for (uint k = 0; k < 3; k++)
        {
            LampPoint q = LampAt(ends, (k + 0.5) / 3.0, along, h);
            float3 p = origin + direction * q.Along;
            float3 l = (p - c) / q.Away;
            float shape;
            if (kind == 0.0)
            {
                // Cône du lampadaire, vers le bas ; un peu de lueur autour de la tête.
                float down = saturate((-l.y - 0.2) / 0.5);
                shape = 0.05 + 0.95 * down * down * (3.0 - 2.0 * down);
            }
            else
            {
                shape = saturate(l.z * kind + 0.35);
            }

            float density = sigma * MistProfile(p.y);
            light += shape * Phase(q.Cosine) * density * exp(-density * (q.Along + q.Away)) * q.Weight;
        }

        float fade = saturate((130.0 - far) / 25.0) * nearRay;
        sum += lamp.ColorRange.rgb * (light / 3.0 * fade);
    }

    return sum * Module1.z;
}

float4 ResolvePS(FullscreenOut input) : SV_Target
{
    float depth = SceneDepth.Load(int3(input.Position.xy, 0));
    float3 direction = ViewRayDirection(input.UV);

    // Dans le sol : le rayon part de la caméra symétrique, sous le sol ; on ne garde que ce qui est au-dessus, du sol à l'objet.
    bool mirror = CameraPos.y < 0.0;
    float start = 0.0;
    if (mirror)
    {
        if (direction.y <= 1e-4)
        {
            return 0.0.xxxx;
        }

        start = -CameraPos.y / direction.y;
    }

    bool sky = depth >= 1.0;
    float end = sky ? SkyDistance : distance(WorldFromDepth(input.UV, depth), CameraPos);
    float span = max(end - start, 0.0);
    float3 origin = CameraPos + direction * start;
    float3 camera = float3(CameraPos.x, abs(CameraPos.y), CameraPos.z);

    // Marche le long du rayon, pas serrés près de la caméra et plus longs au loin, décalés à chaque image (l'anticrénelage les fond).
    float jitter = MarchJitter(int2(input.Position.xy));
    uint steps = Light ? 6u : (mirror ? 7u : 10u);
    float transmittance = 1.0;
    float3 scatter = 0.0.xxx;
    float previous = 0.0;
    [loop]
    for (uint i = 0; i < steps; i++)
    {
        float edge = (i + 1.0) / steps;
        float stepEnd = span * edge * edge;
        float at = (i + jitter) / steps;
        float3 p = origin + direction * (span * at * at);
        // Au loin, la brume s'épaissit plus vite que la physique ne le voudrait : elle mange le fond et ses motifs répétés.
        // Seulement dans la couche basse, celle de la rue : le ciel garde ses nuages.
        float sigma = MistDensity(p) * (1.0 + 1.0 * smoothstep(60.0, 260.0, start + span * at * at) * exp(-max(p.y, 0.0) / 30.0));
        float3 light = AmbientAir(p.y) + GridLight(p) * Module1.y;
        float keep = exp(-sigma * (stepEnd - previous));
        scatter += transmittance * light * (1.0 - keep);
        transmittance *= keep;
        previous = stepEnd;
    }

    // Les lampes, avec l'extinction moyenne du trajet.
    float meanSigma = span > 0.01 ? -log(max(transmittance, 1e-4)) / span : Module1.x;
    scatter += LampScatter(origin, direction, span, Module1.x * clamp(meanSigma / max(Module1.x * MistProfile(origin.y), 1e-5), 0.4, 1.8), camera);

    // Grain lointain : la brume se défait en grains d'environ deux pixels, attachés au monde (ou au ciel), qui cassent les motifs répétés
    // du fond sans scintiller : deux tailles voisines mêlées selon la distance, pour que le grain garde sa taille à l'écran.
    float reachAll = sky ? SkyDistance : end;
    float grainForce = sky ? 0.0 : Module1.w * smoothstep(30.0, 170.0, reachAll);
    if (grainForce > 0.0)
    {
        float meters = reachAll * 2.0 / (Proj[1][1] * Resolution.y);
        float level = log2(max(meters * 2.2, 1e-3));
        float whole = floor(level);
        float3 anchor = CameraPos + direction * end;
        float fine = ValueNoise(anchor / exp2(whole));
        float coarse = ValueNoise(anchor / exp2(whole + 1.0) + float3(7.1, 3.3, 1.9));
        float grain = lerp(fine, coarse, level - whole) - 0.5;
        float k = 1.0 + grainForce * grain * 1.05;
        scatter *= k;
        transmittance = saturate(1.0 - (1.0 - transmittance) * k);
    }

    if (sky)
    {
        return float4(scatter + NightSky(origin, direction) * transmittance, 1.0);
    }

    return float4(scatter, 1.0 - transmittance);
}

// ---------------------------------------------------------------------------------------------------------------
// Lumière volumique (passe 7, hors mode léger).
// ---------------------------------------------------------------------------------------------------------------

// Au-delà, la marche ne compte plus que la lumière diffuse de l'air : les sources lointaines sont mangées par la brume et le grain.
static const float VolumeNear = 48.0;

// Part de la brume dans les cônes des lampadaires et des lampes de mur, lue avec sa forme (nappes, écharpes) : cette brume est plus
// épaisse par endroits qu'une brume lisse, et ce facteur ramène ces halos à la force qu'ils auraient dans une brume lisse.
static const float LampShaped = 0.6;
static const float VolumeFar = 260.0;

// Ombre fixe d'un lampadaire en un point de l'air : une lecture filtrée par la carte (la marche, décalée à chaque image, fait la
// pénombre). Hors de la case de sa vue (au-dessus de la vasque, ou trop sur le côté) : éclairé.
float AirShadow(uint view, float3 p)
{
    // Six lignes par vue (ShadowRowsPerView) : matrice, puis la case de la vue dans l'atlas (coin, côté, plan proche).
    float4 tile = ShadowRows[view * ShadowRowsPerView + 4];
    float4 c = ShadowProject(view, p);
    if (c.w <= tile.w)
    {
        return 1.0;
    }

    float3 uvz = c.xyz / c.w;
    float2 local = (uvz.xy - tile.xy) / tile.z;
    if (any(local <= 0.0) || any(local >= 1.0) || uvz.z >= 1.0)
    {
        return 1.0;
    }

    float2 lo = tile.xy + tile.z * 0.002;
    float2 hi = tile.xy + tile.z * 0.998;
    return ShadowAtlas.SampleCmpLevelZero(ShadowCompare, clamp(uvz.xy, lo, hi), uvz.z - 0.00004);
}

// Diffusion pour la lumière volumique : moitié pic vers l'avant (gouttelettes, g = 0,85), moitié lobe large (g = 0,25, gouttes de
// pluie vues de côté) : le cône d'un lampadaire se lit aussi de profil, pas seulement face à la lampe.
float HenyeyGreenstein(float cosAngle, float g)
{
    float d = max(1.0 + g * g - 2.0 * g * cosAngle, 1e-4);
    return (1.0 - g * g) / (4.0 * PI * d * sqrt(d));
}

float VolumePhase(float cosAngle)
{
    return 0.4 * HenyeyGreenstein(cosAngle, 0.25) + 0.6 * HenyeyGreenstein(cosAngle, 0.85);
}

// Diffusion par les gouttes de pluie, vue en moyenne sur un pas : lobe avant large (lumière réfractée) et une part renvoyée dans toutes
// les directions (reflets sur les gouttes). C'est elle qui dessine le cône sous un lampadaire vu de côté, là où la brume, qui renvoie
// surtout vers l'avant, ne fait qu'un halo autour de la vasque.
float RainPhase(float cosAngle)
{
    return 0.7 * HenyeyGreenstein(cosAngle, 0.6) + 0.3 / (4.0 * PI);
}

// Pluie dans l'air, à la distance t de la caméra : sous les toits et dans la rue seulement ; elle s'éclaircit en haut des façades, où la
// lumière des lampes n'arrive plus. Près de l'objectif, les gouttes se voient une à une (module de la pluie) : elles ne font plus de voile,
// et ne sont pas comptées deux fois.
float RainSigma(float3 p, float t)
{
    float street = saturate((FacadeX + 0.5 - abs(p.x)) / 1.0);
    return Module3.z * street * saturate((26.0 - p.y) / 10.0) * step(0.0, p.y) * smoothstep(4.0, 16.0, t);
}

// Densité de la brume d'un point, avec l'épaississement lointain de la couche basse (comme ResolvePS).
float AirSigma(float3 p, float t)
{
    return MistDensity(p) * (1.0 + smoothstep(60.0, 260.0, t) * exp(-max(p.y, 0.0) / 30.0));
}

// Lumière des sources du tampon diffusée vers la caméra sur le pas [t0, t1] du rayon, par unité d'extinction. Chaque source de la zone
// du point p : sa forme, sa porte, son clignotement, son ombre et la loi de diffusion lus en p (décalé à chaque image) ; sa décroissance
// en 1 / (d² + r0²) intégrée exactement sur tout le pas (atan) : le pic tout près d'une enseigne ou d'une vasque ne fait pas de bruit.
float3 BufferScatter(float3 origin, float3 direction, float t0, float t1, float3 p, float sigma, float rain, uint most)
{
    if (LightInfo.x < 0.5)
    {
        return 0.0.xxx;
    }

    uint2 cell = LightCellAt(p);
    uint count = min(cell.y, most);
    float3 sum = 0.0.xxx;
    [loop]
    for (uint i = 0; i < count; i++)
    {
        VilleLight light = Lights[CellLights[cell.x + i]];
        float3 l;
        float3 reach = LightReach(light, p, l);
        if (dot(reach, reach) <= 1e-12)
        {
            continue;
        }

        float3 c = light.PositionRadius.xyz;
        float r0 = light.Kind.z;
        float3 toLight = c - p;
        float d2 = dot(toLight, toLight);

        // Distance de la source au rayon, adoucie par son rayon, et intégrale de la décroissance sur le pas.
        float3 fromOrigin = c - origin;
        float along = dot(fromOrigin, direction);
        float h = sqrt(max(dot(fromOrigin, fromOrigin) - along * along, 0.0) + r0 * r0);
        float falloff = (atan((t1 - along) / h) - atan((t0 - along) / h)) / h;

        // Les faces lumineuses et les vitrines comptent moins que les lampadaires : nombreuses et larges, elles voileraient toute la rue
        // au lieu d'y mettre des halos. Brume et pluie, chacune avec sa loi de diffusion.
        float cosAngle = dot(l, direction);
        float lamp = light.Kind.x < 0.5 ? 1.0 : 0.0;
        float shade = lamp > 0.5 ? (light.Kind.y >= 0.0 ? AirShadow((uint)light.Kind.y, p) : 1.0) : 1.0;
        float media = sigma * VolumePhase(cosAngle) * lerp(Module2.w, 1.0, lamp) + rain * RainPhase(cosAngle) * lerp(Module3.w, 1.0, lamp);
        sum += reach * ((d2 + r0 * r0) * falloff * shade * media * exp(-sigma * sqrt(d2)));
    }

    return sum * Module2.y;
}

// ---------------------------------------------------------------------------------------------------------------
// Vapeur et fumée (lumière volumique seulement) : quelques panaches, chacun sur une bouche réelle (VilleAtmosphere.Plumes).
// ---------------------------------------------------------------------------------------------------------------

static const uint PlumeMost = 8;

// Part de la lumière des sources dans la vapeur, des faces lumineuses et des vitrines devant celle des lampadaires, et de la lumière
// diffuse de l'air. Réglées sur capture : la vapeur prend la teinte des lumières voisines sans tourner au blanc.
static const float SteamLightScale = 1.0;
static const float SteamPanelScale = 0.3;
static const float SteamAmbient = 4.0;

// Part du vent de la rue que la vapeur prend à 8 m au-dessus de sa bouche : le fond du canyon est abrité. Lacet du panache (m par seconde
// d'âge) et élargissement par seconde d'âge. Mêmes valeurs dans VilleAtmosphere.
static const float PlumeWindTop = 0.4;
static const float PlumeSway = 0.12;
static const float PlumeAgeWidening = 0.08;

// Densité de toute la vapeur devant celle de VilleAtmosphere.PlumeSources, et creux de ses volutes selon la place de la lumière. Réglées
// sur capture.
static const float SteamDensity = 0.9;
static const float SteamRelief = 0.9;

// Distances à l'objectif (m) entre lesquelles la vapeur apparaît : contre lui, elle ne ferait qu'un voile gris égal sur toute l'image. La
// caméra traverse un panache vers t = 37 : ce sont ses volutes, un peu plus loin, qui se voient.
static const float2 SteamClear = float2(0.3, 1.7);

// Vapeur d'une plaque, vue de près : distances à l'objectif (m) où sa matière de près remplace celle de loin, volutes par mètre, et dérive
// dans le vent (m/s).
static const float2 SteamNear = float2(2.0, 6.0);
static const float SteamNearScale = 3.0;
static const float SteamNearDrift = 0.7;

// Lumière de cette vapeur-là : part de celle des lampadaires, qui la blanchirait, et enseignes plus loin dans l'axe du regard (distance où
// elles sont cherchées, en mètres, et force).
static const float SteamNearLamp = 0.65;
static const float SteamAhead = 14.0;
static const float SteamAheadScale = 3.0;

// Lectures de la densité le long d'un rayon : leur écart (m) et leur nombre au plus ; sondages qui bornent d'abord le panache dans sa boîte.
static const float SteamStep = 0.14;
static const float SteamReads = 16.0;
static const uint SteamProbes = 10;

// Part du regard arrêtée par la vapeur à partir de laquelle l'historique de l'air suit son mouvement.
static const float SteamFollow = 0.04;

// Sources lues au plus par la vapeur en un point : les plus fortes de la zone (VilleLighting les range ainsi).
static const uint SteamLights = 8;

// Milieu d'un panache à la hauteur h au-dessus de sa bouche, âge et rayon de la vapeur qui s'y trouve. Elle monte à vitesse constante : la
// hauteur donne l'âge, donc l'instant de sortie. Le milieu suit le jet de la bouche (amorti), le vent (faible au ras de la bouche, plein
// vers 8 m) et un lacet qui dépend de l'instant de sortie : il monte avec la vapeur, et s'ouvre en vieillissant.
float3 PlumeCenter(Plume plume, float h, float time, out float age, out float radius)
{
    float seed = plume.Look.w;
    age = h / plume.Look.y;
    float born = time - age;
    float tau = max(plume.Push.w, 1e-3);
    float3 jet = plume.Push.xyz * (tau * (1.0 - exp(-age / tau)));
    float2 drift = plume.Wind.xy * (lerp(plume.Spread.y, PlumeWindTop, saturate(h / 8.0)) * age);
    float2 sway = float2(sin(born * 1.31 + seed * 5.1) + 0.6 * sin(born * 2.73 + seed * 2.3) + 0.3 * sin(born * 5.9 + seed * 4.7),
                         sin(born * 1.07 + seed * 3.7) + 0.6 * sin(born * 3.11 + seed * 1.3) + 0.3 * sin(born * 5.3 + seed * 2.9)) * (PlumeSway * age);
    radius = plume.Source.w + plume.Spread.x * h + PlumeAgeWidening * age;
    return plume.Source.xyz + jet + float3(drift.x + sway.x, h, drift.y + sway.y);
}

// Tour du panache sur lui-même, d'après la hauteur au-dessus de la bouche.
float PlumeTurn(float h)
{
    return 0.7 * h / (0.45 + 0.5 * h);
}

// Deux valeurs indépendantes en une lecture de la tuile de bruit : de quoi tordre un panache.
float2 TileBend(float2 q)
{
    float2 cell = floor(q);
    float2 f = q - cell;
    f = f * f * (3.0 - 2.0 * f);
    return NoiseTile.SampleLevel(LinearWrap, (cell + f + 0.5) / 256.0, 0.0).rg - 0.5;
}

// Vapeur d'un panache en p : x = densité (par m), y = part de la lumière reçue, d'après les creux et les bosses (1 en moyenne).
// Au ras d'une plaque, la vapeur ne fuit que par le joint, en filets, et l'eau y est encore un gaz : on ne la voit presque pas. Elle se
// condense en montant, ses filets se rejoignent, puis elle s'use par ses trous et se déchire avant de disparaître : jamais un bloc posé au
// sol, ni une colonne aux bords droits. La matière est un bruit attaché à la vapeur (place autour du milieu, instant de sortie) : elle
// monte, tourne, s'étire et se défait avec elle ; de près, celle d'une plaque ne dépend plus que de la place et du temps. Des bouffées font
// varier le débit. close : 1 contre l'objectif, 0 à quelques mètres (SteamClose). Tout ne dépend que du temps de la scène.
float2 PlumeSteam(Plume plume, float3 p, float close)
{
    float dy = p.y - plume.Source.y;
    float h = max(dy, 0.0);
    float age;
    float radius;
    float3 off = p - PlumeCenter(plume, h, Time, age, radius);
    off.y = min(dy, 0.0);
    float worn = age / plume.Spread.z;
    float r2 = dot(off, off) / (radius * radius);
    if (worn >= 1.0 || r2 >= 2.25)
    {
        return float2(0.0, 1.0);
    }

    // Place dans le panache, en rayons : il tourne un peu sur lui-même en montant, et un bruit lent le plie.
    float seed = plume.Look.w;
    float born = Time - age;
    float s;
    float c;
    sincos(PlumeTurn(h) + 0.9 * sin(born * 0.83 + seed), s, c);
    float2 at = float2(off.x * c - off.z * s, off.x * s + off.z * c) / radius;
    at += TileBend(float2(born * 1.7 + seed * 17.0, dot(at, float2(0.83, 0.62)) + age * 0.4 + seed * 5.0)) * (0.65 * saturate(age * 1.5));

    // Du joint au panache entier : un anneau étroit qui s'ouvre et se remplit.
    float open = lerp(1.0, smoothstep(0.0, 0.9, h), plume.Wind.w);
    float ring = (length(at) - 0.92 * (1.0 - open)) / lerp(0.2, 0.75, open);
    float inside = exp(-0.5 * ring * ring);

    // Il y a de la matière là où le bruit dépasse ce seuil. inmost : part de la matière de près, sur une plaque ; ailleurs, les volutes sont
    // seulement plus tranchées de près.
    float inmost = close * plume.Wind.w;
    float sharp = close - inmost;
    float high = saturate(h / 3.0);
    float bare = lerp(0.61, 0.32, inside) + 0.07 * (1.0 - open) + 0.1 * smoothstep(0.45, 1.0, worn) - 0.09 * high + 0.08 * sharp;
    float body = 0.0;
    float relief = 0.0;
    [branch]
    if (inmost < 1.0)
    {
        // Trois octaves, qui ne montent pas à la même vitesse : la vapeur bouillonne. Les fines comptent plus de près ; inutile de les lire
        // là où, même au plus fort, elles ne passeraient pas le seuil. Celle d'une plaque, grande et vue en pleine rue, a des bords plus fondus.
        float2 edge = float2(-0.1 * plume.Wind.w, 0.38 + 0.14 * high - 0.12 * sharp + 0.14 * plume.Wind.w);
        float3 q = float3(at.x * 2.2 + seed * 31.0, born * 2.8 + seed * 7.0, at.y * 2.2);
        float wide = TileNoise(q);
        float n = wide * (0.53 - 0.11 * sharp) - bare;
        [branch]
        if (n + 0.47 + 0.11 * sharp > edge.x)
        {
            n += TileNoise(q * float3(2.3, 2.1, 2.3) + float3(5.3, 1.7 + age * 0.5, seed * 19.0)) * (0.31 + 0.02 * sharp)
               + TileNoise(q * float3(5.1, 4.7, 5.1) + float3(1.9, 6.2 - age * 0.9, 3.7)) * (0.16 + 0.09 * sharp);
            body = smoothstep(edge.x, edge.y, n) * (1.0 - inmost);

            // Relief : la même volute, lue un peu plus loin vers la lumière. Plus mince de ce côté : c'est un bord, il est clair ; plus
            // épaisse : un creux, il est à l'ombre.
            const float reach = 0.35;
            float2 side = float2(plume.Key.x * c - plume.Key.z * s, plume.Key.x * s + plume.Key.z * c) * reach;
            relief = (wide - TileNoise(q + float3(side.x * 2.2, -plume.Key.y * reach * radius / plume.Look.y * 2.8, side.y * 2.2))) * (1.0 - inmost);
        }
    }

    // De près, le regard prend en long cette colonne couchée par le vent : un bruit attaché à elle y ferait des rayures. Sa matière est alors
    // un bruit aussi fin dans tous les sens, que le vent emporte d'un bloc : de larges volutes fondues, repliées par endroits, et des trous
    // qui laissent voir la rue. Son décalage est choisi pour les instants où la caméra y passe (t = 36 à 37,5).
    [branch]
    if (inmost > 0.0)
    {
        float3 q = (p - plume.Source.xyz - float3(SteamNearDrift, plume.Look.y, 0.0) * Time) * SteamNearScale + float3(seed * 3.0, 9.2, 11.0);
        q.xz += TileBend(q.xy * 0.45 + q.z * 0.3) * 1.4;
        float wide = TileNoise(q + float3(5.3, 1.7, 2.9));
        float n = 0.8 * TileNoise(q * 0.7 + float3(1.4, 20.6, 18.6)) + 0.6 * wide - lerp(1.125, 0.675, inside);
        [branch]
        if (n + 0.35 > 0.0)
        {
            float2 fine = float2(TileNoise(q * 2.3 + float3(1.9, 6.2, 3.7)), TileNoise(q * 5.1 + float3(8.9, 2.2, 0.7)));
            float fold = sin((wide * 0.55 + fine.x * 0.3 + fine.y * 0.15) * (PI / 0.35));
            fold *= fold;
            // Elle se raréfie bien avant la limite du panache, qui se verrait de si près comme une coupe droite.
            float core = inmost * (1.0 - smoothstep(0.7, 2.1, r2));
            body += smoothstep(0.0, 0.55, n + 0.25 * fine.x + 0.1 * fine.y) * (1.0 + 2.0 * fold * fold) * core;
            relief += (wide - TileNoise(q + float3(5.3, 1.7, 2.9) + plume.Key.xyz * 0.5)) * inmost;
        }
    }

    body *= 1.0 - smoothstep(1.6, 2.25, r2);
    if (body <= 0.0)
    {
        return float2(0.0, 1.0);
    }

    float puff = lerp(1.0, 0.2 + 1.6 * TileNoise(float3(seed * 13.0, born * 0.8, 3.1)), plume.Spread.w);
    float thin = plume.Source.w * plume.Source.w / (radius * radius);
    float cold = h / plume.Wind.z;
    float seen = 1.0 - exp(-cold * sqrt(cold));
    float fade = exp(-h / plume.Look.z) * saturate((1.0 - worn) / 0.3);
    return float2(plume.Look.x * SteamDensity * thin * seen * fade * body * puff, clamp(1.0 + SteamRelief * plume.Key.w * relief, 0.4, 1.8));
}

// Diffusion par la vapeur : plus dense que la brume, elle renvoie la lumière plus également (diffusions multiples), avec un pic avant.
float SteamPhase(float cosAngle)
{
    return 0.55 * HenyeyGreenstein(cosAngle, 0.6) + 0.45 / (4.0 * PI);
}

// Lumière reçue par la vapeur en p, par unité d'extinction : lumière diffuse de l'air, sources de la zone (tampon des lumières, avec
// l'ombre fixe des lampadaires), et lumières de la ruelle près d'elle. Éteinte par la brume entre la source et p.
float3 SteamLight(float3 p, float3 direction, float sigma, uint most)
{
    float3 sum = AmbientAir(p.y) * SteamAmbient;
    if (LightInfo.x < 0.5)
    {
        return sum;
    }

    uint2 cell = LightCellAt(p);
    uint count = min(cell.y, most);
    float3 lit = 0.0.xxx;
    [loop]
    for (uint i = 0; i < count; i++)
    {
        VilleLight light = Lights[CellLights[cell.x + i]];
        float3 l;
        float3 reach = LightReach(light, p, l);
        if (dot(reach, reach) <= 1e-12)
        {
            continue;
        }

        float lamp = light.Kind.x < 0.5 ? 1.0 : 0.0;
        float shade = lamp > 0.5 && light.Kind.y >= 0.0 ? AirShadow((uint)light.Kind.y, p) : 1.0;
        float d = distance(light.PositionRadius.xyz, p);
        lit += reach * (SteamPhase(dot(l, direction)) * shade * lerp(SteamPanelScale, 1.0, lamp) * exp(-sigma * d));
    }

    if (NearAlley(p))
    {
        [loop]
        for (uint j = AlleyLightFirst(); j < (uint)LightInfo.x; j++)
        {
            float3 l;
            float3 reach = AlleyLightReach(Lights[j], p, l);
            lit += reach * SteamPhase(dot(l, direction));
        }
    }

    return sum + lit * SteamLightScale;
}

// Part de la matière de près à cette distance de l'objectif.
float SteamClose(float t)
{
    return 1.0 - smoothstep(SteamNear.x, SteamNear.y, t);
}

// Couleur des enseignes que la caméra voit à travers la vapeur où elle marche. Trop loin pour l'éclairer comme les autres sources
// (SteamLight), elles s'y étalent en lueur autour d'elles : la vapeur renvoie surtout vers l'avant. Lues dans la zone du sol plus loin dans
// l'axe du regard ; chacune s'éteint à sa portée de ce point, sans marche d'une zone à l'autre. Leur part blanche compte peu.
float3 SteamSigns(float3 p, float3 direction, uint most)
{
    float3 ahead = p + float3(direction.x, 0.0, direction.z) * SteamAhead;
    uint2 cell = LightCellAt(ahead);
    uint count = LightInfo.x < 0.5 ? 0u : min(cell.y, most);
    float3 sum = 0.0;
    [loop]
    for (uint i = 0; i < count; i++)
    {
        VilleLight light = Lights[CellLights[cell.x + i]];
        if (abs(light.Kind.x - 1.0) > 0.5)
        {
            continue;
        }

        float3 to = light.PositionRadius.xyz - p;
        float d2 = dot(to, to);
        float gap = distance(light.PositionRadius.xz, ahead.xz) / light.PositionRadius.w;
        float window = saturate(1.0 - gap * gap);
        float flicker = light.Color.w >= 0.0 ? VilleSignFlicker((uint)light.Color.w, Time) : 1.0;
        float3 tint = light.Color.rgb - 0.8 * min(light.Color.r, min(light.Color.g, light.Color.b));
        sum += tint * (window * window * flicker * HenyeyGreenstein(dot(to, direction) * rsqrt(d2), 0.7) / (d2 + 20.0));
    }

    return sum * SteamAheadScale;
}

// Panaches que le rayon traverse, dans l'ordre de la distance : boîte de chacun coupée à [0, span]. Rangés par une suite fixe
// d'échanges (indices connus à la compilation) : ceux que le rayon manque (entrée à 1e9) vont à la fin.
uint PlumeSpans(float3 origin, float3 direction, float span, out float3 spans[PlumeMost])
{
    uint count;
    uint stride;
    Plumes.GetDimensions(count, stride);
    float3 inverse = 1.0 / (abs(direction) > 1e-6 ? direction : (direction >= 0.0 ? 1e-6 : -1e-6));
    uint hits = 0;
    [unroll]
    for (uint k = 0; k < PlumeMost; k++)
    {
        spans[k] = float3(1e9, 1e9, k);
        if (k < count)
        {
            float3 t0 = (Plumes[k].Low.xyz - origin) * inverse;
            float3 t1 = (Plumes[k].High.xyz - origin) * inverse;
            float3 near = min(t0, t1);
            float3 far = max(t0, t1);
            float enter = max(max(max(near.x, near.y), near.z), 0.0);
            float leave = min(min(min(far.x, far.y), far.z), span);
            if (leave > enter)
            {
                spans[k] = float3(enter, leave, k);
                hits++;
            }
        }
    }

    [unroll]
    for (uint sweep = 1; sweep < PlumeMost; sweep++)
    {
        [unroll]
        for (uint j = PlumeMost - 1; j >= sweep; j--)
        {
            float3 a = spans[j - 1];
            float3 b = spans[j];
            bool swap = b.x < a.x;
            spans[j - 1] = swap ? b : a;
            spans[j] = swap ? a : b;
        }
    }

    return hits;
}

// Tronçon du rayon qui passe vraiment dans le panache : sa boîte, large du vent et du lacet, est presque vide. Quelques sondages de son
// milieu et de son rayon suffisent, sans sa matière.
bool PlumeReach(Plume plume, float3 origin, float3 direction, inout float a, inout float b)
{
    float gap = (b - a) / SteamProbes;
    float first = 1e9;
    float last = -1e9;
    float least = 1e9;
    float closest = a;
    [loop]
    for (uint i = 0; i <= SteamProbes; i++)
    {
        float t = a + gap * i;
        float3 p = origin + direction * t;
        float age;
        float radius;
        float3 off = p - PlumeCenter(plume, max(p.y - plume.Source.y, 0.0), Time, age, radius);
        float r2 = dot(off.xz, off.xz) / (radius * radius);
        if (r2 < least)
        {
            least = r2;
            closest = t;
        }

        if (r2 < 2.25)
        {
            first = min(first, t);
            last = max(last, t);
        }
    }

    // Un sondage peut manquer le bord : un écart de plus de chaque côté.
    a = max(a, min(first, closest) - gap);
    b = min(b, max(last, closest) + gap);
    return least < 6.0;
}

// Mouvement à l'écran de la vapeur en p depuis l'image précédente : elle monte, dérive, tourne et s'ouvre pendant que la caméra avance.
// inmost : part de la matière de près (PlumeSteam), que le vent emporte d'un bloc.
float2 PlumeMotion(Plume plume, float3 p, float inmost)
{
    float past = plume.Low.w;
    float h = max(p.y - plume.Source.y, 0.0);
    float lower = max(h - plume.Look.y * past, 0.0);
    float age;
    float radius;
    float narrower;
    float3 off = p - PlumeCenter(plume, h, Time, age, radius);
    float3 from = PlumeCenter(plume, lower, Time - past, age, narrower);
    float s;
    float c;
    sincos(PlumeTurn(h) - PlumeTurn(lower), s, c);
    from.xz += float2(off.x * c - off.z * s, off.x * s + off.z * c) * (narrower / radius);
    from = lerp(from, p - float3(SteamNearDrift, plume.Look.y, 0.0) * past, inmost);
    float4 here = mul(float4(p, 1.0), ViewProjNoJitter);
    float4 before = mul(float4(from, 1.0), PrevViewProjNoJitter);
    return (here.xy / max(here.w, 0.05) - before.xy / max(before.w, 0.05)) * float2(0.5, -0.5);
}

// La vapeur d'un panache sur [a, b] du rayon, ajoutée devant ce qui reste de la marche. Lectures à écart fixe, décalées à chaque image ; la
// dernière ne compte que pour le bout qu'elle couvre : leur nombre changeait d'une ligne à l'autre là où le sol coupe le rayon, et y
// laissait des barres. Lumière lue au centre de la vapeur traversée, une fois par tiers si le tronçon est long : de l'intérieur, le côté du
// lampadaire et celui des enseignes n'ont pas la même teinte. Le tirage décide aussi à quelle longueur, entre 1,5 et 2,5 m : pas de ligne
// à la limite.
void SteamBlock(uint index, float3 origin, float3 direction, float a, float b, float jitter, float sigma, uint most, inout float3 scatter, inout float transmittance, inout float3 steamSeen)
{
    Plume plume = Plumes[index];
    if (!PlumeReach(plume, origin, direction, a, b))
    {
        return;
    }

    a = min(max(a, SteamClear.x), b);
    float reads = clamp((b - a) / SteamStep, 4.0, SteamReads);
    float dt = (b - a) / reads;
    float j = 0.0;
    float through = 1.0;
    uint lots = b - a > 1.5 + jitter ? 3u : 1u;
    [loop]
    for (uint lot = 1; lot <= lots; lot++)
    {
        float lit = 0.0;
        float weight = 0.0;
        float middle = 0.0;
        float limit = lot < lots ? ceil(reads * lot / lots) : reads;
        [loop]
        while (j < limit && through > 0.01)
        {
            float part = min(reads - j, 1.0);
            float t = a + dt * (j + part * frac(jitter + j * 0.618034));
            float2 steam = PlumeSteam(plume, origin + direction * t, SteamClose(t));
            float keep = exp(-steam.x * smoothstep(SteamClear.x, SteamClear.y, t) * dt * part);
            float seen = through * (1.0 - keep);
            weight += seen;
            lit += seen * steam.y;
            middle += seen * t;
            through *= keep;
            j += 1.0;
        }

        if (weight > 1e-3)
        {
            float3 p = origin + direction * (middle / weight);
            float inmost = SteamClose(middle / weight) * plume.Wind.w;
            float3 light = SteamLight(p, direction, sigma, min(most, SteamLights));
            [branch]
            if (inmost > 0.0)
            {
                light = lerp(light, light * SteamNearLamp + SteamSigns(p, direction, most), inmost);
            }

            scatter += transmittance * lit * light;
            steamSeen += transmittance * weight * float3(PlumeMotion(plume, p, inmost), 1.0);
        }
    }

    transmittance *= through;
}

// Un tronçon de la marche, de a à b, en steps pas dont les bords suivent ((i / steps) ^ power) : serrés près de la caméra. Les panaches
// dont l'entrée tombe dans un pas y passent, avant la brume de ce pas (next : le prochain panache de la liste rangée).
void MarchSegment(float3 origin, float3 direction, float a, float b, uint steps, float power, uint most, float jitter, float3 spans[PlumeMost], uint hits, inout uint next, inout float3 scatter, inout float transmittance, inout float3 steamSeen)
{
    if (b <= a)
    {
        return;
    }

    float previous = a;
    [loop]
    for (uint i = 0; i < steps; i++)
    {
        float stepEnd = a + (b - a) * pow((i + 1.0) / steps, power);
        float t = a + (b - a) * pow((i + jitter) / steps, power);
        float3 p = origin + direction * t;
        float sigma = AirSigma(p, t);
        [loop]
        while (next < hits && spans[next].x < stepEnd)
        {
            SteamBlock((uint)spans[next].z, origin, direction, spans[next].x, spans[next].y, jitter, sigma, most, scatter, transmittance, steamSeen);
            next++;
        }

        float keep = exp(-sigma * (stepEnd - previous));
        float3 light = AmbientAir(p.y) + GridLight(p) * Module1.y;
        if (most > 0u)
        {
            // Les sources, déjà multipliées par la diffusion de la brume et de la pluie : à la transmission du milieu du pas. La pluie
            // n'éteint presque rien : ses gouttes renvoient vers l'avant l'essentiel de ce qu'elles arrêtent.
            light += BufferScatter(origin, direction, previous, stepEnd, p, sigma, RainSigma(p, t), most) / max(1.0 - keep, 1e-6) * sqrt(keep);
        }

        scatter += transmittance * light * (1.0 - keep);
        transmittance *= keep;
        previous = stepEnd;
    }
}

// Rayon d'un pixel de l'image de la marche : celui qui passe par son centre, posé sur l'image entière (même choix dans les trois passes).
// Ainsi l'historique se relit à l'endroit exact où la marche l'a écrit, sans flou qui s'accumule d'une image à l'autre.
float2 MarchUV(int2 marchPixel)
{
    return (marchPixel + 0.5) / Module3.xy;
}

// Pixel de l'image entière sous ce point : sa profondeur est celle du rayon.
int2 FullPixelAt(float2 uv)
{
    return min(int2(uv * Resolution), int2(Resolution) - 1);
}

// Lumière des lampes de mur de la ruelle dans la brume, absentes de la marche : une à une, sur le segment [0, span] du rayon, sommées sur
// six points fixes (LampAt). Le tirage ne choisit que l'endroit où la forme de la brume est lue, une fois par paire de points et là où il
// y a le plus de lumière.
float3 AlleyLampScatter(float3 origin, float3 direction, float span, float jitter)
{
    uint count = (uint)Module0.w;
    float3 sum = 0.0.xxx;
    [loop]
    for (uint i = (uint)Module2.x; i < count; i++)
    {
        AirLamp lamp = Lamps[i];
        float3 c = lamp.PositionKind.xyz;
        float kind = lamp.PositionKind.w;
        float reach = lamp.ColorRange.w;
        float far = distance(c, CameraPos);
        float along = dot(c - origin, direction);
        float h = max(distance(origin + direction * along, c), 0.02);
        float ta = 0.0;
        float tb = span;
        ClipToRoom(kind, origin, direction, ta, tb);
        if (far > 130.0 || h > reach || tb <= ta)
        {
            continue;
        }

        float2 ends = LampEnds(ta, tb, along, h);
        float light = 0.0;
        [loop]
        for (uint pair = 0; pair < 3; pair++)
        {
            float2 part = 0.0;
            [unroll]
            for (uint k = 0; k < 2; k++)
            {
                LampPoint q = LampAt(ends, (pair * 2 + k + 0.5) / 6.0, along, h);
                float3 l = (origin + direction * q.Along - c) / q.Away;
                float clear = Module1.x * LampShaped * MistProfile(origin.y + direction.y * q.Along);
                part[k] = saturate(l.z * kind + 0.35) * Phase(q.Cosine) * clear * exp(-clear * (q.Along + q.Away)) * q.Weight + 1e-9;
            }

            // Le point de la paire où la lumière cumulée atteint la part tirée.
            float whole = part.x + part.y;
            float want = whole * frac(jitter + pair * 0.618034);
            float next = step(part.x, want);
            float inside = saturate((want - next * part.x) / lerp(part.x, part.y, next));
            float3 p = origin + direction * LampAt(ends, (pair * 2 + next + inside) / 6.0, along, h).Along;
            light += whole * MistDensity(p) / (Module1.x * MistProfile(p.y));
        }

        float nearRay = saturate((reach - h) / (reach * 0.35));
        sum += lamp.ColorRange.rgb * (light / 6.0 * saturate((130.0 - far) / 25.0) * nearRay);
    }

    return sum * Module1.z;
}

struct MarchOut
{
    float4 Air : SV_Target0;     // lumière diffusée, et part de la scène encore visible
    float4 Steam : SV_Target1;   // SteamImage
};

MarchOut MarchPS(FullscreenOut input)
{
    float2 uv = MarchUV(int2(input.Position.xy));
    float depth = SceneDepth.Load(int3(FullPixelAt(uv), 0));
    float3 direction = ViewRayDirection(uv);
    bool sky = depth >= 1.0;
    float span = sky ? SkyDistance : distance(WorldFromDepth(uv, depth), CameraPos);
    float3 origin = CameraPos;

    // Décalage de la marche : change à chaque image, l'historique le fond.
    float jitter = MarchJitter(int2(input.Position.xy));
    float transmittance = 1.0;
    float3 scatter = 0.0.xxx;
    float3 spans[PlumeMost];
    uint hits = PlumeSpans(origin, direction, span, spans);
    uint next = 0;
    float3 steamSeen = 0.0;
    MarchSegment(origin, direction, 0.0, min(span, VolumeNear), 28u, 1.35, 12u, jitter, spans, hits, next, scatter, transmittance, steamSeen);
    MarchSegment(origin, direction, VolumeNear, min(span, VolumeFar), 12u, 1.6, 5u, jitter, spans, hits, next, scatter, transmittance, steamSeen);
    MarchSegment(origin, direction, VolumeFar, span, 4u, 1.0, 0u, jitter, spans, 0u, next, scatter, transmittance, steamSeen);

    // Lampes de mur de la ruelle, que la marche ne lit pas dans le tampon : une à une, dans la brume avec sa forme lue à chaque échantillon. Pas de mise à
    // l'échelle par l'extinction moyenne du rayon : elle compterait deux fois la brume plus épaisse (la ruelle devenait laiteuse),
    // et la vapeur traversée en plus.
    scatter += AlleyLampScatter(origin, direction, span, jitter);
    MarchOut o;
    o.Air = float4(scatter, transmittance);
    o.Steam = float4(steamSeen, 0.0);
    return o;
}

// Historique relu là où la vapeur était, entre quatre pixels : par Catmull-Rom (cinq lectures filtrées, sans les coins), sinon il
// s'adoucirait à chaque image et les volutes avec.
float4 SteamHistory(float2 uv)
{
    float2 at = uv * Module3.xy;
    float2 middle = floor(at - 0.5) + 0.5;
    float2 f = at - middle;
    float2 w0 = f * (-0.5 + f * (1.0 - 0.5 * f));
    float2 w1 = 1.0 + f * f * (-2.5 + 1.5 * f);
    float2 w2 = f * (0.5 + f * (2.0 - 1.5 * f));
    float2 w3 = f * f * (-0.5 + 0.5 * f);
    float2 w12 = w1 + w2;
    float2 t0 = (middle - 1.0) / Module3.xy;
    float2 t12 = (middle + w2 / w12) / Module3.xy;
    float2 t3 = (middle + 2.0) / Module3.xy;
    float4 sum = History.SampleLevel(LinearClamp, t12, 0.0) * (w12.x * w12.y)
               + History.SampleLevel(LinearClamp, float2(t0.x, t12.y), 0.0) * (w0.x * w12.y)
               + History.SampleLevel(LinearClamp, float2(t3.x, t12.y), 0.0) * (w3.x * w12.y)
               + History.SampleLevel(LinearClamp, float2(t12.x, t0.y), 0.0) * (w12.x * w0.y)
               + History.SampleLevel(LinearClamp, float2(t12.x, t3.y), 0.0) * (w12.x * w3.y);
    return sum / (w12.x * w12.y + (w0.x + w3.x) * w12.y + w12.x * (w0.y + w3.y));
}

// Historique : le point vu par ce pixel, reprojeté dans l'image précédente ; borné par la moyenne et l'écart type du voisinage de la
// marche, pour qu'un objet découvert ne traîne pas la brume d'un autre. Là où de la vapeur passe devant, c'est elle qu'il suit : de près,
// elle traverse l'écran bien plus vite que le fond, et ses volutes se moyenneraient en un voile gris.
float4 SettlePS(FullscreenOut input) : SV_Target
{
    int2 pixel = int2(input.Position.xy);
    int2 size = int2(Module3.xy);
    float4 current = MarchImage.Load(int3(pixel, 0));
    float4 m1 = 0.0;
    float4 m2 = 0.0;
    float3 steam = 0.0;
    [unroll]
    for (int y = -1; y <= 1; y++)
    {
        [unroll]
        for (int x = -1; x <= 1; x++)
        {
            int3 at = int3(clamp(pixel + int2(x, y), 0, size - 1), 0);
            float4 v = MarchImage.Load(at);
            m1 += v;
            m2 += v * v;
            steam += SteamImage.Load(at).xyz;
        }
    }

    m1 /= 9.0;
    float4 deviation = sqrt(max(m2 / 9.0 - m1 * m1, 0.0));
    if (Module2.z <= 0.0)
    {
        return current;
    }

    float2 uv = MarchUV(pixel);
    float depth = SceneDepth.Load(int3(FullPixelAt(uv), 0));
    float3 world = depth >= 1.0 ? CameraPos + ViewRayDirection(uv) * SkyDistance : WorldFromDepth(uv, depth);
    float4 clip = mul(float4(world, 1.0), PrevViewProjNoJitter);
    float2 before = clip.xy / clip.w * float2(0.5, -0.5) + 0.5;
    float2 steamBefore = uv - steam.xy / max(steam.z, 1e-4);
    float4 history;
    [branch]
    if (steam.z > 9.0 * SteamFollow && all(steamBefore > 0.0) && all(steamBefore < 1.0))
    {
        history = SteamHistory(steamBefore);
    }
    else
    {
        if (clip.w <= 0.0 || any(before <= 0.0) || any(before >= 1.0))
        {
            return current;
        }

        // L'image de la marche couvre l'image entière : même place dans les deux.
        history = History.SampleLevel(LinearClamp, before, 0.0);
    }

    float4 lo = min(m1 - deviation * 1.25, current);
    float4 hi = max(m1 + deviation * 1.25, current);
    return lerp(current, clamp(history, lo, hi), Module2.z);
}

// Distance de la caméra au point vu par un pixel de l'image entière (le ciel, très loin).
float SeenDistance(int2 pixel)
{
    float depth = SceneDepth.Load(int3(pixel, 0));
    return depth >= 1.0 ? 1e5 : distance(WorldFromDepth((pixel + 0.5) * InvResolution, depth), CameraPos);
}

// Pose en pleine résolution : les neuf pixels voisins de l'image de la marche, pondérés par l'écart à ce pixel (compté en pixels de la
// marche, pour garder la même douceur à toute taille) et par l'écart de distance : un poteau fin garde sa brume à lui, pas celle du
// fond. Puis ciel et grain, comme ResolvePS.
float4 ComposePS(FullscreenOut input) : SV_Target
{
    int2 pixel = int2(input.Position.xy);
    int2 size = int2(Module3.xy);
    float depth = SceneDepth.Load(int3(pixel, 0));
    float3 direction = ViewRayDirection(input.UV);
    bool sky = depth >= 1.0;
    float end = sky ? SkyDistance : distance(WorldFromDepth(input.UV, depth), CameraPos);
    float seen = sky ? 1e5 : end;

    float2 scale = Module3.xy * InvResolution;
    int2 base = min(int2((pixel + 0.5) * scale), size - 1);
    float spread = 1.2 * scale.y * scale.y;
    float4 sum = 0.0;
    float total = 0.0;
    float4 nearest = 0.0;
    float closest = 1e9;
    [unroll]
    for (int y = -1; y <= 1; y++)
    {
        [unroll]
        for (int x = -1; x <= 1; x++)
        {
            int2 h = clamp(base + int2(x, y), 0, size - 1);
            float2 at = MarchUV(h);
            float other = SeenDistance(FullPixelAt(at));
            float4 v = History.Load(int3(h, 0));
            float2 offset = at * Resolution - (pixel + 0.5);
            float gap = abs(other - seen);
            float relative = gap / (seen * 0.04 + 0.15);
            float w = exp(-dot(offset, offset) * spread) * exp(-relative * relative);
            sum += v * w;
            total += w;
            if (gap < closest)
            {
                closest = gap;
                nearest = v;
            }
        }
    }

    float4 fog = total > 1e-4 ? sum / total : nearest;
    float3 scatter = fog.rgb;
    float transmittance = saturate(fog.a);

    // Grain lointain, comme ResolvePS.
    float grainForce = sky ? 0.0 : Module1.w * smoothstep(30.0, 170.0, end);
    if (grainForce > 0.0)
    {
        float meters = end * 2.0 / (Proj[1][1] * Resolution.y);
        float level = log2(max(meters * 2.2, 1e-3));
        float whole = floor(level);
        float3 anchor = CameraPos + direction * end;
        float fine = ValueNoise(anchor / exp2(whole));
        float coarse = ValueNoise(anchor / exp2(whole + 1.0) + float3(7.1, 3.3, 1.9));
        float grain = lerp(fine, coarse, level - whole) - 0.5;
        float k = 1.0 + grainForce * grain * 1.05;
        scatter *= k;
        transmittance = saturate(1.0 - (1.0 - transmittance) * k);
    }

    if (sky)
    {
        return float4(scatter + NightSky(CameraPos, direction) * transmittance, 1.0);
    }

    return float4(scatter, 1.0 - transmittance);
}
