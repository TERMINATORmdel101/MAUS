// Benchmark MAUS, désert : sol, tempête, ciel et soleil, communs à tous les shaders de la scène (voir Scenes/Desert/PLAN.md).
// Registre b0 : FrameConstants commun ; Params0 = (front, haut du mur, force de la tempête, poussière au sol), Params1 = (sens du vent,
// vent à 10 m, chemin de l'air), Params2 = (vers l'amont, temps). b1 : DesertShared. t10 à t13 : champs du sol, bruit, voiles du processeur.
#ifndef DESERT_COMMON_HLSLI
#define DESERT_COMMON_HLSLI
#include "common.hlsli"

// Direction du rayon tirée de la seule rotation de la vue. RayDirection passe par InvViewProj, inversée en float avec un plan proche
// à 5 cm et un plan lointain à 30 km : l'erreur d'arrondi change à chaque image et l'image sautait d'environ un pixel et demi
// (même défaut que la Terre et la montagne). Ici, ni position ni profondeur n'interviennent.
// ViewRayDirection est définie une seule fois, dans common.hlsli, pour toutes les scènes (même calcul qu'ici auparavant).

cbuffer DesertShared : register(b1)
{
    float4 VeilWindow;  // xy = coin de la fenêtre des voiles (x, z), z = 1 / taille d'une case, w = 1 si le processeur a publié
    float4 VeilSize;    // xy = cases (x, z), z = 1 / nombre de grains par case pour une densité de 1, w = nombre de grains près de l'objectif
    float4 Module0;
    float4 Module1;
    float4 Module2;
    float4 Module3;
};

Texture2D<float4> FieldsNear : register(t10);
Texture2D<float4> FieldsFar : register(t11);
Texture2D<float4> NoiseTile : register(t12);
Texture2D<float2> VeilField : register(t13);

// Mêmes valeurs que DesertTerrain en C#.
static const float2 FieldCenter = float2(0.0, 1024.0);
static const float NearSize = 4096.0;
static const float FarSize = 32768.0;
static const float DuneWavelength = 150.0;
static const float SecondaryWavelength = 41.0;
static const float ReposeSlope = 0.62;

// Sens du transport par le vent dominant qui a formé les dunes (DesertTerrain.DuneAxis) : autre que le vent de la tempête.
static const float2 DuneAxis = float2(-0.976644, -0.214862);

// Plus haut que tout le sol (m) : au-dessus, un rayon qui monte ne touche plus rien.
static const float TerrainCeiling = 70.0;

// Le ciel est compté à cette distance (m).
static const float SkyDistance = 16000.0;

// Extinction de la poussière par couleur, ramenée au vert : le bleu est arrêté un peu plus, le soleil voilé tourne à l'orange.
static const float3 DustTint = float3(0.78, 1.0, 1.32);

float StormFront() { return Params0.x; }
float WallTop() { return Params0.y; }
float StormStrength() { return Params0.z; }
float HazeGround() { return Params0.w; }
float2 Downwind() { return Params1.xy; }
float WindSpeed() { return Params1.z; }
float AirDrift() { return Params1.w; }
float2 Upwind() { return Params2.xy; }
float SceneTime() { return Params2.z; }

float2 SecondaryAxis()
{
    // Sens des dunes secondaires : l'axe des dunes tourné de 58 degrés (DesertTerrain.SecondaryAxis).
    float2 d = DuneAxis;
    float c = 0.52991926, s = 0.84804810;
    return float2(d.x * c - d.y * s, d.x * s + d.y * c);
}

// ---------------------------------------------------------------------------------------------------------------
// Sol.
// ---------------------------------------------------------------------------------------------------------------

// Champs lents (DesertTerrain.Fields) : grille proche, lointaine au-delà, fondues sur le bord de la proche.
float4 TerrainFields(float2 xz)
{
    float2 uvFar = (xz - FieldCenter) / FarSize + 0.5;
    float2 uvNear = (xz - FieldCenter) / NearSize + 0.5;
    float edge = max(abs(uvNear.x - 0.5), abs(uvNear.y - 0.5)) * 2.0;
    [branch]
    if (edge >= 0.995)
    {
        return FieldsFar.SampleLevel(LinearClamp, uvFar, 0.0);
    }

    float4 nearFields = FieldsNear.SampleLevel(LinearClamp, uvNear, 0.0);
    [branch]
    if (edge < 0.94)
    {
        return nearFields;
    }

    return lerp(nearFields, FieldsFar.SampleLevel(LinearClamp, uvFar, 0.0), smoothstep(0.94, 0.995, edge));
}

// Profil d'une dune (DesertTerrain.DuneProfile) : pente au vent bombée, crête vive en 1 - lee, face d'avalanche plane, creux arrondi.
float DuneProfile(float s, float lee)
{
    float crest = 1.0 - lee;
    float h = s < crest ? 1.0 - pow(1.0 - saturate(s / crest), 1.7) : saturate((1.0 - s) / lee);
    const float k = 0.07;
    return (sqrt(h * h + k * k) - k) / (sqrt(1.0 + k * k) - k);
}

// Ce que le sol sait d'un point, pour la matière : place dans la période des grandes dunes, part de face d'avalanche, hauteur des dunes.
struct DunePoint
{
    float Height;
    float Phase;      // s, de 0 (creux) à 1 - Lee (crête), puis la face jusqu'à 1
    float Lee;        // largeur de la face d'avalanche dans la période
    float Amplitude;  // hauteur des grandes dunes (m)
    float Floor;      // fond (m)
};

DunePoint DuneAt(float2 xz)
{
    float4 f = TerrainFields(xz);
    float phase = dot(xz, DuneAxis) / DuneWavelength + f.x;
    float s = frac(phase);
    float amplitude = f.y;
    float lee = clamp(amplitude / (ReposeSlope * DuneWavelength), 0.07, 0.42);
    float main = amplitude * DuneProfile(s, lee);

    float phase2 = dot(xz, SecondaryAxis()) / SecondaryWavelength + f.z;
    float s2 = frac(phase2);
    float amplitude2 = 0.16 * amplitude + 0.8;
    float lee2 = clamp(amplitude2 / (ReposeSlope * SecondaryWavelength), 0.07, 0.4);
    float back = smoothstep(0.02, 0.2, s) * (1.0 - smoothstep(1.0 - lee - 0.16, 1.0 - lee - 0.03, s));

    DunePoint d;
    d.Height = f.w + main + back * amplitude2 * DuneProfile(s2, lee2);
    d.Phase = s;
    d.Lee = lee;
    d.Amplitude = amplitude;
    d.Floor = f.w;
    return d;
}

float TerrainHeight(float2 xz)
{
    return DuneAt(xz).Height;
}

// ---------------------------------------------------------------------------------------------------------------
// Bruits lus dans une tuile (VilleAtmosphere.NoiseTile, reprise telle quelle) : une lecture filtrée par octave.
// ---------------------------------------------------------------------------------------------------------------

float TileNoise(float3 q)
{
    float3 cell = floor(q);
    float3 f = frac(q);
    f = f * f * (3.0 - 2.0 * f);
    float2 uv = (cell.xz + float2(37.0, 17.0) * cell.y + f.xz + 0.5) / 256.0;
    float2 layers = NoiseTile.SampleLevel(LinearWrap, uv, 0.0).rg;
    return lerp(layers.x, layers.y, f.y);
}

// Bruit 2D d'une lecture, interpolation adoucie : sa pente reste continue (pas de damier dans les normales qui en dérivent).
float TileNoise2(float2 q)
{
    float2 cell = floor(q);
    float2 f = frac(q);
    f = f * f * (3.0 - 2.0 * f);
    return NoiseTile.SampleLevel(LinearWrap, (cell + f + 0.5) / 256.0, 0.0).r;
}

// ---------------------------------------------------------------------------------------------------------------
// Tempête : poussière en suspension, mur du front (haboob).
// ---------------------------------------------------------------------------------------------------------------

// Coordonnée vers l'amont (m) : le mur occupe tout ce qui est au-delà du front.
float UpwindDistance(float3 p)
{
    return dot(p.xz, Upwind());
}

float Lateral(float3 p)
{
    float2 u = Upwind();
    return dot(p.xz, float2(u.y, -u.x));
}

// Avancée du front à une hauteur et en un lieu donnés (m) : lobes de 300 à 900 m, tête qui avance un peu au-dessus du sol (courant de
// densité), ventre qui recule en haut.
float FrontBulge(float lateral, float y)
{
    float top = WallTop();
    float lobes = (TileNoise2(float2(lateral / 610.0, 3.7)) - 0.5) * 360.0 + (TileNoise2(float2(lateral / 230.0 + 9.1, y / 520.0)) - 0.5) * 160.0;
    float nose = 70.0 * exp(-pow((y - 0.12 * top) / (0.16 * top), 2.0));
    return lobes + nose - 0.25 * max(y - 0.5 * top, 0.0);
}

// Haut du mur en ce lieu (m), qui varie le long du front.
float WallHeightAt(float lateral)
{
    return WallTop() * (0.72 + 0.56 * TileNoise2(float2(lateral / 900.0 + 41.0, 12.3)));
}

// Forme lisse du mur, sans le détail des volutes : de 0 hors du mur à 1 en plein dedans. Sert aussi à l'ombre du mur sur le reste.
float WallShape(float3 p)
{
    float lateral = Lateral(p);
    float inside = UpwindDistance(p) - StormFront() - FrontBulge(lateral, p.y);
    float height = WallHeightAt(lateral);
    return smoothstep(-40.0, 160.0, inside) * (1.0 - smoothstep(0.55 * height, 1.05 * height, p.y));
}

// Extinction dans le mur (par mètre) : forme lisse, rongée par des volutes en chou-fleur qui roulent vers le haut sur le front ; des
// bourgeons de 40 m sur les grandes volutes, un bord franc (érosion raide) pour que chaque lobe se lise et prenne le soleil rasant.
float WallSigma(float3 p, bool detail)
{
    float shape = WallShape(p);
    [branch]
    if (shape <= 0.0)
    {
        return 0.0;
    }

    float sigma = 0.024;
    if (!detail)
    {
        return sigma * shape;
    }

    float t = SceneTime();
    float3 roll = float3(0.0, t * 3.5, 0.0) + float3(Upwind().x, 0.0, Upwind().y) * (StormFront() - 3300.0);
    float3 q = (p + roll) / 260.0;
    float billow = 1.0 - abs(TileNoise(q) * 2.0 - 1.0);
    float buds = smoothstep(0.25, 0.75, TileNoise((p + roll * 1.2) / 40.0 + 8.7));
    billow = billow * 0.5 + (1.0 - abs(TileNoise(q * 2.7 + 5.3) * 2.0 - 1.0)) * 0.3 + buds * 0.2;
    float fine = TileNoise((p + roll * 1.4) / 45.0) * 0.7 + TileNoise((p + roll * 1.7) / 17.0 + 3.1) * 0.3;
    float erode = saturate((shape * 1.35 - (1.0 - billow) * 0.85 - fine * 0.24) * 3.4);
    return sigma * erode;
}

// Poussière en suspension hors du mur (par mètre) : elle s'allège en montant, et s'épaissit devant le front (air chassé par le mur).
float HazeSigma(float3 p)
{
    float ahead = StormFront() - UpwindDistance(p);
    float outflow = 0.0012 * exp(-max(ahead, 0.0) / 350.0) * exp(-max(p.y, 0.0) / 260.0);
    return HazeGround() * exp(-max(p.y, 0.0) / 420.0) + outflow;
}

// Trous du mur vers le soleil (de 0,012 à 1, facteur de son épaisseur) : là où le rayon vers le soleil traverse la face, quelques passages
// plus minces, larges de 40 à 120 m, et un jour plus fréquent sous le ventre du mur, juste au-dessus du sol. Lus au point de traversée,
// le même pour tout le rayon : le soleil rasant qui perce dessine des rais dans la poussière devant le mur. Ils montent avec les volutes.
float WallGaps(float3 p, float3 l)
{
    float toward = dot(l.xz, Upwind());
    float reach = (StormFront() + 120.0 - UpwindDistance(p)) / max(toward, 1e-3);
    [branch]
    if (toward < 1e-3 || reach <= 0.0)
    {
        return 1.0;
    }

    float3 c = p + l * reach;
    float t = SceneTime();
    float holes = TileNoise2(float2(Lateral(c) / 95.0 + 21.0, (c.y - 5.0 * t) / 60.0 + 4.0));
    float low = exp(-max(c.y, 0.0) / 110.0);
    float open = smoothstep(0.58 - 0.16 * low, 0.76 - 0.1 * low, holes) * (0.55 + 0.45 * TileNoise2(float2(Lateral(c) / 410.0 + 2.0, 7.5)));
    return lerp(1.0, 0.012, open);
}

// Épaisseur optique (vert) de la poussière entre un point et le soleil : la brume par une intégrale exacte de l'exponentielle, le mur et
// l'air chassé par cinq lectures de sa forme lisse, de plus en plus espacées, le mur aminci là où il a des trous.
float SunDepth(float3 p)
{
    float3 l = SunDir;
    float sy = max(l.y, 0.02);
    float depth = HazeGround() * 420.0 * exp(-max(p.y, 0.0) / 420.0) / sy;
    float gaps = WallGaps(p, l);
    float previous = 0.0;
    [unroll]
    for (int i = 0; i < 5; i++)
    {
        float s = 60.0 * exp2(i * 1.35);
        float3 q = p + l * s;
        float ahead = StormFront() - UpwindDistance(q);
        float outflow = 0.0012 * exp(-max(ahead, 0.0) / 350.0) * exp(-max(q.y, 0.0) / 260.0);
        depth += (WallSigma(q, false) * gaps + outflow) * (s - previous);
        previous = s;
    }

    return depth;
}

float3 SunTransmittance(float3 p)
{
    return exp(-SunDepth(p) * DustTint);
}

// ---------------------------------------------------------------------------------------------------------------
// Ciel et lumière d'ambiance.
// ---------------------------------------------------------------------------------------------------------------

// Ciel clair d'une fin d'après-midi au désert, avant la poussière (la passe de l'air l'ajoute) : bleu profond en haut, horizon pâle et
// chaud mais jamais blanc, plus laiteux du côté du soleil que de l'autre ; auréole serrée autour du soleil.
float3 ClearSky(float3 direction)
{
    float up = saturate(direction.y);
    float mu = dot(direction, SunDir);
    float3 zenith = float3(0.10, 0.24, 0.58);
    float3 horizon = lerp(float3(0.50, 0.55, 0.60), float3(0.66, 0.60, 0.50), saturate(mu * 0.5 + 0.5));
    float3 sky = lerp(horizon, zenith, pow(up, 0.5));
    float aureole = 0.45 * pow(saturate(mu), 40.0) + 0.06 * pow(saturate(mu), 6.0);
    return sky * 0.85 + aureole * float3(1.0, 0.84, 0.62);
}

// Disque du soleil, limbe assombri (luminance très au-delà du seuil du halo : il éblouit tant que la poussière le laisse passer), et
// auréole de diffraction par la poussière, serrée, qui grandit avec la tempête : le disque voilé a un bord doux, pas découpé.
float3 SunDisc(float3 direction)
{
    float mu = dot(direction, SunDir);
    const float cosRadius = 0.99996;
    float r = saturate((1.0 - mu) / (1.0 - cosRadius));
    float limb = sqrt(saturate(1.0 - r * r));
    float disc = 9000.0 * (0.4 + 0.6 * limb) * smoothstep(1.0, 0.93, r);
    float storm = StormStrength();
    float corona = (40.0 + 900.0 * storm) * exp(-(1.0 - mu) / (1.0 - cosRadius) * 0.45) + (2.0 + 14.0 * storm) * exp(-(1.0 - mu) * 1400.0);
    return SunColor * (disc + corona);
}

// Lumière reçue du ciel par une surface tournée vers le haut, à cette force de tempête : bleutée par temps clair, brun orangé ensuite.
float3 SkyAmbient(float3 p)
{
    float s = StormStrength();
    float3 clear = float3(0.20, 0.27, 0.40);
    float3 dusty = float3(0.36, 0.24, 0.14);
    float3 ambient = lerp(clear, dusty, smoothstep(0.1, 0.7, s));
    float shade = 1.0 - 0.55 * smoothstep(0.3, 1.0, s) * saturate(WallShape(p + float3(0.0, 200.0, 0.0)) + 0.3);
    return ambient * shade;
}

// Voiles du processeur : grains en saltation par mètre carré (x) et leur hauteur moyenne (y), en ce point de la fenêtre ; 0 au dehors.
float2 CpuVeil(float2 xz, out float inside)
{
    float2 cell = (xz - VeilWindow.xy) * VeilWindow.z;
    float2 uv = cell / VeilSize.xy;
    float2 edge = saturate(min(uv, 1.0 - uv) * 8.0);
    inside = VeilWindow.w * edge.x * edge.y;
    [branch]
    if (inside <= 0.0)
    {
        return 0.0;
    }

    return VeilField.SampleLevel(LinearClamp, uv, 0.0);
}

#endif
