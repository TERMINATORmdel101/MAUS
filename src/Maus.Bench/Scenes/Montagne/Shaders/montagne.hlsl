// Benchmark MAUS 2.0, « Aube en montagne » : une seule marche plein écran par pixel. Relief réel (altitudes en mètres, t0) affiné par
// un bruit de détail près de la caméra ; roche, éboulis, pelouses et neige d'après des photographies CC0 (t1 à t6) ; forêt placée arbre par
// arbre par le processeur (t9 à t14, montagne_foret.hlsl), touchée par les rayons, le sol assombri au pied de chaque arbre ; ombre vers le soleil marchée dans le relief, avec la courbure de la Terre (ombres longues, lumière qui descend des sommets) ;
// ciel et air calculés par diffusion simple de Rayleigh et de Mie, avec l'ozone (mêmes coefficients que la Terre vue de l'orbite) ;
// mer de nuages et neige soufflée en volume, d'après l'air du processeur (t7) ; voile d'altitude ; étoiles. Code original (GPL-3.0).
#include "common.hlsli"

// Params0 : temps, hauteur du soleil (radians), forêt présente, air du processeur présent
// Params1 : vent (x vers l'est, y vers le nord, m/s), chauffage des pentes, temps de l'air publié
// Params2 : pas du relief, pas de l'ombre, pas de l'air bas, pas du ciel
// Params3 : côté de la grille de l'air, côté d'une case (m), demi-côté de la carte (m), côté d'un pixel du relief (m)

Texture2D<float> Relief : register(t0);
// Photographies, réunies au chargement (MontagneImages.cs) pour tenir dans six emplacements :
Texture2D Grains : register(t1);        // roche : clarté, chaleur ; éboulis : clarté, part d'herbe
Texture2D StoneNormals : register(t2);  // pentes de la roche (rouge, vert) et des éboulis (bleu, alpha)
Texture2D TurfColor : register(t3);     // pelouse sèche
Texture2D OutcropColor : register(t4);  // pelouse à affleurements
Texture2D MeadowColor : register(t5);   // pré à cailloux
Texture2D SnowNormals : register(t6);   // pentes de la neige (rouge, vert) et des affleurements (bleu, alpha)
StructuredBuffer<float4> Air : register(t7);
Texture2D Ambient : register(t8);

struct MountainOut
{
    float4 Color : SV_Target0;
    float2 Velocity : SV_Target1;
    float Distance : SV_Target2;
};

// ---------------------------------------------------------------------------------------------------------------
// Atmosphère (kilomètres, depuis le centre de la Terre). Coefficients de Bruneton et Neyret (2008) et de Hillaire (2020).
// ---------------------------------------------------------------------------------------------------------------

static const float EarthRadius = 6371.0;
static const float AirTop = 6471.0;
static const float3 RayleighScattering = float3(5.802e-3, 13.558e-3, 33.1e-3);
static const float MieScattering = 3.996e-3;
static const float MieExtinction = 4.440e-3;
static const float3 OzoneAbsorption = float3(0.650e-3, 1.881e-3, 0.085e-3);
static const float SunRadius = 0.00465;

float3 ToPlanet(float3 world)
{
    return float3(world.x * 0.001, EarthRadius + world.y * 0.001, world.z * 0.001);
}

// Distances d'entrée et de sortie d'une sphère centrée sur la Terre (négatives si derrière).
float2 SphereHit(float3 o, float3 d, float radius)
{
    float b = dot(o, d);
    float c = dot(o, o) - radius * radius;
    float h = b * b - c;
    if (h < 0.0)
    {
        return float2(1e9, -1e9);
    }
    h = sqrt(h);
    return float2(-b - h, -b + h);
}

// Densités relatives : Rayleigh (8 km), Mie (1,2 km), ozone (couche de 25 ± 15 km).
float3 AirDensity(float r)
{
    float h = max(r - EarthRadius, 0.0);
    return float3(exp(-h / 8.0), exp(-h / 1.2), max(0.0, 1.0 - abs(h - 25.0) / 15.0));
}

float3 Extinction(float3 d)
{
    return RayleighScattering * d.x + MieExtinction * d.y + OzoneAbsorption * d.z;
}

// Lumière du soleil qui arrive en un point : transmission jusqu'en haut de l'air, éteinte en douceur quand le disque passe sous l'horizon
// de la Terre (abaissement de l'horizon avec l'altitude : les sommets voient le soleil avant les vallées).
float3 SunTransmittance(float3 p, float3 sun, int steps)
{
    float r = length(p);
    float mu = dot(p / r, sun);
    float horizon = -sqrt(max(0.0, 1.0 - (EarthRadius / r) * (EarthRadius / r)));
    float visible = smoothstep(-SunRadius, SunRadius, mu - horizon);
    if (visible <= 0.0)
    {
        return 0.0.xxx;
    }
    float far = SphereHit(p, sun, AirTop).y;
    float ds = far / steps;
    float3 depth = 0.0;
    [loop]
    for (int i = 0; i < steps; i++)
    {
        depth += AirDensity(length(p + sun * ((i + 0.5) * ds)));
    }
    return exp(-Extinction(depth * ds)) * visible;
}

float RayleighPhase(float c)
{
    return 3.0 / (16.0 * PI) * (1.0 + c * c);
}

float HenyeyGreenstein(float c, float g)
{
    float g2 = g * g;
    return (1.0 - g2) / (4.0 * PI * pow(max(1.0 + g2 - 2.0 * g * c, 1e-4), 1.5));
}

// Mie de Cornette-Shanks.
float MiePhase(float c)
{
    const float g = 0.8;
    float g2 = g * g;
    return 3.0 / (8.0 * PI) * ((1.0 - g2) * (1.0 + c * c)) / ((2.0 + g2) * pow(max(1.0 + g2 - 2.0 * g * c, 1e-4), 1.5));
}

// ---------------------------------------------------------------------------------------------------------------
// Relief : carte repliée en miroir au-delà du bord, avec un bruit qui casse la symétrie du lointain.
// ---------------------------------------------------------------------------------------------------------------

// Bruit de gradient 2D (quatre coins au lieu de huit) : le relief et les matières en font un usage intensif.
float2 Gradient2(float2 cell)
{
    uint h = HashU(asuint((int)cell.x) * 1597334677u ^ HashU(asuint((int)cell.y) * 3812015801u));
    float a = h * (TAU / 4294967296.0);
    return float2(cos(a), sin(a));
}

float Noise2(float2 p)
{
    float2 i = floor(p);
    float2 f = p - i;
    float2 u = f * f * f * (f * (f * 6.0 - 15.0) + 10.0);
    float a = dot(Gradient2(i), f);
    float b = dot(Gradient2(i + float2(1, 0)), f - float2(1, 0));
    float c = dot(Gradient2(i + float2(0, 1)), f - float2(0, 1));
    float d = dot(Gradient2(i + float2(1, 1)), f - float2(1, 1));
    return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y) * 1.4;
}

float Fbm2(float2 p, int octaves)
{
    float sum = 0.0, amplitude = 0.5;
    [loop]
    for (int i = 0; i < octaves; i++)
    {
        sum += amplitude * Noise2(p);
        p = float2(p.x * 1.6 - p.y * 1.2, p.x * 1.2 + p.y * 1.6);
        amplitude *= 0.5;
    }
    return sum;
}

float2 MapUV(float2 xz)
{
    float side = 2.0 * Params3.z;
    return float2(xz.x / side + 0.5, 0.5 - xz.y / side);
}

float2 MirrorUV(float2 uv)
{
    float2 m = frac(uv * 0.5) * 2.0;
    return m > 1.0 ? 2.0 - m : m;
}

float MapHeight(float2 xz, float lod)
{
    float2 uv = MapUV(xz);
    float h = Relief.SampleLevel(LinearClamp, MirrorUV(uv), lod);
    float outside = saturate((max(abs(uv.x - 0.5), abs(uv.y - 0.5)) - 0.5) * 12.0);
    if (outside > 0.0)
    {
        h += outside * (Fbm2(xz / 7000.0, 3) * 1400.0 + 250.0);
    }
    return h;
}

// Détail sous la résolution des données (17 m) : arêtes et ressauts, plus marqués sur la roche raide, éteints au loin.
float DetailHeight(float2 xz, float t)
{
    float fade = saturate(1.0 - t / 7000.0);
    if (fade <= 0.0)
    {
        return 0.0;
    }
    float ridged = 1.0 - abs(Noise2(xz / 46.0));
    float d = Fbm2(xz / 140.0, 3) * 22.0 + ridged * ridged * 7.0;
    if (t < 1500.0)
    {
        d += Noise2(xz / 9.0) * 1.6;
    }
    return d * fade;
}

float TerrainHeight(float2 xz, float t, float pixelAngle)
{
    float lod = log2(max(1.0, t * pixelAngle / Params3.w));
    return MapHeight(xz, lod) + DetailHeight(xz, t);
}

// Pendant la marche : le détail seulement près de la surface (il ne dépasse jamais 40 m).
float MarchHeight(float3 p, float t, float pixelAngle)
{
    float lod = log2(max(1.0, t * pixelAngle / Params3.w));
    float h = MapHeight(p.xz, lod);
    return p.y - h > 45.0 ? h : h + DetailHeight(p.xz, t);
}

// ---------------------------------------------------------------------------------------------------------------
// Air des vallées (processeur) : haut de la mer de nuages, neige soufflée et son altitude, par case, lu en bilinéaire.
// ---------------------------------------------------------------------------------------------------------------

float4 AirCell(int2 c)
{
    int n = (int)Params3.x;
    c = clamp(c, 0, n - 1);
    return Air[c.y * n + c.x];
}

float4 AirAt(float2 xz)
{
    if (Params0.w < 0.5)
    {
        // Sans le processeur : une couche plate qui baisse avec le chauffage.
        return float4(4020.0 - Params1.z * 300.0, 0.0, 0.0, 0.0);
    }
    float n = Params3.x;
    float2 uv = MirrorUV(MapUV(xz));
    float2 g = uv * n - 0.5;
    int2 i = (int2)floor(g);
    float2 f = g - i;
    return lerp(lerp(AirCell(i), AirCell(i + int2(1, 0)), f.x), lerp(AirCell(i + int2(0, 1)), AirCell(i + int2(1, 1)), f.x), f.y);
}

// ---------------------------------------------------------------------------------------------------------------
// Ombre du relief vers le soleil, avec la courbure de la Terre (le relief lointain s'abaisse de d² / 2R).
// ---------------------------------------------------------------------------------------------------------------

float TerrainShadow(float3 p, float3 sun, int steps, float softness, float lodBias)
{
    float lit = 1.0;
    float s = 6.0;
    [loop]
    for (int i = 0; i < steps; i++)
    {
        float3 q = p + sun * s;
        if (q.y > 9400.0)
        {
            break;
        }
        float drop = s * s / (2.0 * EarthRadius * 1000.0);
        float lod = log2(max(1.0, s / 400.0)) + lodBias;
        float h = MapHeight(q.xz, lod) + (s < 600.0 ? DetailHeight(q.xz, s * 4.0) : 0.0);
        float above = q.y + drop - h;
        lit = min(lit, softness * above / s);
        if (lit < -0.05)
        {
            break;
        }
        s += clamp(abs(above) * 0.45, 8.0 + s * 0.02, 1800.0);
        if (s > 70000.0)
        {
            break;
        }
    }
    return smoothstep(0.0, 1.0, saturate(lit));
}

#include "montagne_foret.hlsl"

// ---------------------------------------------------------------------------------------------------------------
// Ciel : diffusion simple le long du rayon, avec l'ombre de la Terre. Air entre la caméra et le relief : même calcul, plus l'ombre
// des crêtes (rayons du matin) et un grain qui casse le voile du lointain.
// ---------------------------------------------------------------------------------------------------------------

float3 AirLight(float3 eyeWorld, float3 dir, float tWorld, float3 sun, int steps, int shadowSteps, out float3 transmittance)
{
    float3 o = ToPlanet(eyeWorld);
    float2 top = SphereHit(o, dir, AirTop);
    float far = top.y;
    if (tWorld > 0.0)
    {
        far = min(far, tWorld * 0.001);
    }
    else
    {
        float2 ground = SphereHit(o, dir, EarthRadius);
        if (ground.x > 0.0)
        {
            far = min(far, ground.x);
        }
    }
    float c = dot(dir, sun);
    float pr = RayleighPhase(c);
    float pm = MiePhase(c);
    float3 sum = 0.0;
    float3 depth = 0.0;
    float prev = 0.0;
    const float jitter = 0.5;
    [loop]
    for (int i = 0; i < steps; i++)
    {
        // Pas resserrés près de l'œil : la densité y change le plus.
        float a = (i + 1.0) / steps;
        float t = far * a * a;
        float tm = far * ((i + jitter) / steps) * ((i + jitter) / steps);
        float ds = t - prev;
        prev = t;
        float3 p = o + dir * tm;
        float3 d = AirDensity(length(p));
        depth += d * ds;
        float3 sunLight = SunTransmittance(p, sun, 4);
        if (shadowSteps > 0 && tm < 60.0)
        {
            float3 w = eyeWorld + dir * (tm * 1000.0);
            if (w.y < 9000.0)
            {
                sunLight *= TerrainShadow(w, sun, shadowSteps, 4.0, 4.0);
            }
        }
        float3 scatter = RayleighScattering * d.x * pr + MieScattering * d.y * pm;
        // Diffusion multiple approchée : un fond isotrope, bleu, qui tient la nuit bleue et l'ombre des vallées.
        float3 multiple = (RayleighScattering * d.x + MieScattering * d.y) * float3(0.30, 0.42, 0.75) * 0.06 * saturate(sun.y * 6.0 + 0.55);
        sum += exp(-Extinction(depth)) * (scatter * sunLight + multiple) * ds;
    }
    transmittance = exp(-Extinction(depth));
    return sum * SunColor;
}

// Lumière du ciel reçue par une surface tournée vers le haut, d'après le ciel au zénith et à l'horizon côté soleil.
float3 SkyAmbient(float3 world, float3 sun)
{
    float3 tz, th;
    float3 zenith = AirLight(world, float3(0, 1, 0), -1.0, sun, 6, 0, tz);
    float3 side = AirLight(world, normalize(float3(sun.x, 0.12, sun.z)), -1.0, sun, 6, 0, th);
    return (zenith * 0.6 + side * 0.4) * PI;
}

float3 Stars(float3 dir)
{
    float3 g = dir * 900.0;
    float3 cell = floor(g);
    float h = Hash31(cell);
    if (h < 0.9975)
    {
        return 0.0;
    }
    float3 c = cell + 0.5 + (Hash33(cell) - 0.5) * 0.6;
    float d = length(g - c);
    float twinkle = 0.7 + 0.3 * sin(Time * (3.0 + h * 40.0) + h * 100.0);
    float3 tint = lerp(float3(1.0, 0.85, 0.7), float3(0.75, 0.85, 1.0), frac(h * 731.0));
    return tint * exp(-d * d * 18.0) * twinkle * ((h - 0.9975) / 0.0025) * 0.03;
}

// Voile d'altitude (cirrus, 10,5 km) : il prend le soleil bien avant le relief et rosit le premier.
float4 HighVeil(float3 eyeWorld, float3 dir, float3 sun)
{
    if (dir.y < 0.01)
    {
        return 0.0;
    }
    float t = (10500.0 - eyeWorld.y) / dir.y;
    float3 p = eyeWorld + dir * t;
    float2 wind = Params1.xy * Time * 9.0;
    float2 q = (p.xz + wind) / 9000.0;
    q = float2(q.x * 0.55 + q.y * 0.3, q.y * 1.6 - q.x * 0.2);
    float n = Fbm2(q, 5) + 0.35 * Fbm2(q * 3.7 + 11.0, 3);
    float density = saturate(n * 1.8 - 0.05) * saturate(1.0 - t / 140000.0);
    if (density <= 0.0)
    {
        return 0.0;
    }
    float3 sunT = SunTransmittance(ToPlanet(p), sun, 6);
    float c = dot(dir, sun);
    float3 lit = SunColor * sunT * (HenyeyGreenstein(c, 0.6) * 0.6 + 0.08);
    float3 tz;
    float3 ambient = AirLight(p, float3(0, 1, 0), -1.0, sun, 3, 0, tz) * 0.8;
    return float4(lit + ambient, density * 0.55);
}

// ---------------------------------------------------------------------------------------------------------------
// Matières : règle et photographies posées sans grille (montagne_matieres.hlsl)
// ---------------------------------------------------------------------------------------------------------------

#include "montagne_matieres.hlsl"

// Scintillement de la neige : des cristaux tirés par cellule de la taille d'un pixel, chacun avec sa facette.
float SnowGlint(float3 p, float3 n, float3 v, float3 l, float t, float pixelAngle)
{
    float cellSize = max(t * pixelAngle * 1.3, 0.02);
    float3 cell = floor(p / cellSize);
    float3 h = Hash33(cell);
    if (h.x < 0.86)
    {
        return 0.0;
    }
    float3 facet = normalize(n + (Hash33(cell * 1.7 + 3.1) - 0.5) * 0.9);
    float3 hv = normalize(v + l);
    float g = pow(saturate(dot(facet, hv)), 900.0);
    return g * (h.y + 0.3) * 60.0 * saturate(1.0 - t / 6000.0);
}

// Pied de chaque arbre sur le relief affiné tel que la marche le verra depuis la caméra de cette image (le détail du relief s'éteint
// avec la distance) : calculé une fois par arbre et par image, relu en t14 par la traversée de la forêt.
RWStructuredBuffer<float> ForestBaseOut : register(u0);

[numthreads(64, 1, 1)]
void ForestBaseCS(uint3 id : SV_DispatchThreadID)
{
    uint count, stride;
    ForestTrees.GetDimensions(count, stride);
    if (id.x >= count)
    {
        return;
    }
    uint4 v = ForestTrees[id.x];
    float2 c = asfloat(v.xy);
    ForestBaseOut[id.x] = MapHeight(c, 0.0) + DetailHeight(c, length(float3(c.x, asfloat(v.z), c.y) - CameraPos));
}

// Lumière du ciel, une fois par image (cible de 1 × 1, relue en t8 par la marche).
float4 AmbientPS(FullscreenOut input) : SV_Target
{
    return float4(SkyAmbient(CameraPos, SunDir), 1.0);
}

// ---------------------------------------------------------------------------------------------------------------
// Image
// ---------------------------------------------------------------------------------------------------------------

// Direction du rayon tirée de la seule rotation de la vue (décalage de l'anticrénelage compris). RayDirection passe par
// InvViewProj, inversée en float avec le plan proche à 1 m et le lointain à 150 km : la profondeur du point lointain s'y lit comme
// 1 - 1/150 000 arrondi, l'erreur change à chaque image et l'image entière sautait d'un à deux pixels (tremblement).
// ViewRayDirection est définie une seule fois, dans common.hlsli, pour toutes les scènes (même calcul qu'ici auparavant).

MountainOut MountainPS(FullscreenOut input)
{
    MountainOut o;
    float3 ro = CameraPos;
    float3 rd = ViewRayDirection(input.UV);
    float3 sun = SunDir;
    float pixelAngle = 2.0 * InvResolution.y / Proj[1][1];
    float2 pixel = input.Position.xy;
    float dither = InterleavedNoise(pixel);
    int terrainSteps = (int)Params2.x;

    // 1. Marche dans le relief : pas proportionnels à la hauteur au-dessus du sol, puis dichotomie. tLow : dernier point de la
    //    marche avant que le rayon passe pour la première fois au ras du relief, à hauteur d'arbre (une crête frôlée, ou le
    //    relief touché) ; la boucle reste aussi légère qu'avant la forêt.
    float t = 2.0;
    float tPrev = t;
    float hit = -1.0;
    float tLow = 1e9;
    [loop]
    for (int i = 0; i < terrainSteps; i++)
    {
        float3 p = ro + rd * t;
        if ((p.y > 9600.0 && rd.y > 0.0) || t > 120000.0)
        {
            break;
        }
        float d = p.y - MarchHeight(p, t, pixelAngle);
        if (d < t * pixelAngle * 0.5)
        {
            float a = tPrev, b = t;
            [loop]
            for (int k = 0; k < 6; k++)
            {
                float m = 0.5 * (a + b);
                float3 q = ro + rd * m;
                if (q.y - TerrainHeight(q.xz, m, pixelAngle) < 0.0)
                {
                    b = m;
                }
                else
                {
                    a = m;
                }
            }
            hit = 0.5 * (a + b);
            break;
        }
        tLow = d < ForestTop ? min(tLow, tPrev) : tLow;
        tPrev = t;
        t += max(d * (t < 3000.0 ? 0.45 : 0.6), 1.5 + t * 0.002);
    }

    // 2. La forêt : de ce point jusqu'au relief touché (ou jusqu'à forestReach, tirée par pixel : passage sans couture vers la
    //    canopée des matières), les arbres que le rayon croise ; un arbre sur une crête se découpe ainsi sur le ciel ou sur
    //    le versant d'en face. Pas sous l'épaisseur opaque de la mer de nuages, où ils seraient invisibles : le rayon s'arrête
    //    à l'altitude où il y entre, au-dessus du point touché.
    bool forest = ForestOn();
    float forestReach = ForestFar * (0.82 + 0.18 * dither);
    float treeT = hit > 0.0 ? min(hit, forestReach) : (tLow < 1e8 ? forestReach : 0.0);
    tLow = min(tLow, tPrev);
    uint treeCode = NoTree;
    if (forest && treeT > tLow)
    {
        if (hit > 0.0 && rd.y < 0.0)
        {
            float3 ph = ro + rd * hit;
            if ((ForestPage((int2)floor((ph.xz + Params3.z) / ForestBucket)) & ForestPageNear) != 0u)
            {
                treeT = min(treeT, (AirAt(ph.xz).x - 150.0 - ro.y) / rd.y);
            }
        }
        if (treeT > tLow)
        {
            ForestTrace(ro, rd, tLow, 128, treeT, treeCode);
        }
    }
    bool treeFound = treeCode != NoTree;

    float3 color;
    float3 airT;
    float distance;
    float3 dir;
    float surfaceT = treeFound ? treeT : hit;

    if (surfaceT > 0.0)
    {
        float3 p = ro + rd * surfaceT;
        float3 v = normalize(ro - p);
        Surface s;
        float ao;
        float3 n;
        float3 shadowFrom;
        // Ce qui distingue un arbre du sol dans la suite est donné par chaque branche, et la suite ne lit plus ni le rayon ni
        // ce qu'a trouvé la traversée : rien de cela ne reste gardé pendant le calcul des matières. Mesuré le 21/12 : 1,2 ms
        // de moins par image, forêt éteinte comprise ; la cause n'est pas établie (voir PLAN.md, « Arbres visibles »).
        bool isTree;
        float inner;
        if (treeFound)
        {
            TreeSurface tree = TreeSurfaceAt(ro, rd, surfaceT, treeCode);
            // Un arbre : aiguilles sombres, cœur de la couronne plus sombre encore ; la lumière du ciel baisse vers le pied et dans
            // la forêt dense.
            float cover = saturate(ForestCoverAt(p.xz, 0.0).r);
            s.Albedo = TreeAlbedo(tree);
            s.Normal = tree.Normal;
            s.Roughness = 0.9;
            s.Snow = 0.0;
            s.Forest = 1.0;
            s.Canopy = 0.0;
            n = float3(0.0, 1.0, 0.0);
            ao = lerp(0.3, 1.0, tree.U) * lerp(1.0, 0.55, tree.Inner) * (1.0 - cover * 0.3 * (1.0 - tree.U));
            shadowFrom = p + sun * 0.3 + float3(0.0, 1.5, 0.0);
            isTree = true;
            inner = tree.Inner;
        }
        else
        {
            float e = max(Params3.w * 0.6, surfaceT * pixelAngle * 1.5);
            float hx0 = TerrainHeight(p.xz - float2(e, 0), surfaceT, pixelAngle);
            float hx1 = TerrainHeight(p.xz + float2(e, 0), surfaceT, pixelAngle);
            float hz0 = TerrainHeight(p.xz - float2(0, e), surfaceT, pixelAngle);
            float hz1 = TerrainHeight(p.xz + float2(0, e), surfaceT, pixelAngle);
            // Divisée par sa longueur, et non multipliée par l'inverse : le compilateur replierait cette multiplication dans les
            // additions de la règle des matières, et garderait la normale deux fois.
            float3 up = float3(hx0 - hx1, 2.0 * e, hz0 - hz1);
            n = up / length(up);
            s = Material(p, n, surfaceT, pixelAngle, forestReach);
            // Occlusion : creux de vallée et pied de paroi plus sombres que les crêtes ; sol de la forêt plus sombre sous ses arbres.
            ao = saturate(0.55 + (p.y - MapHeight(p.xz, 6.0)) / 500.0) * (1.0 - s.Forest * 0.45) * (1.0 - (s.Forest - s.Canopy) * 0.35);
            shadowFrom = p + n * (2.0 + surfaceT * 0.002);
            isTree = false;
            inner = 0.0;
        }

        // Direction du rayon, retrouvée depuis le point touché (la position de la caméra est lue dans la matrice de la vue : le
        // compilateur ne la confond pas avec celle qui a servi à calculer le point, et ne garde pas la direction d'origine ;
        // même raison que ci-dessus).
        float3 toward = (p - InvView[3].xyz) / surfaceT;
        float3 sunT = SunTransmittance(ToPlanet(p), sun, 8);
        float shadow = 0.0;
        if (dot(sunT, 1.0) > 1e-5 && (isTree || dot(n, sun) > -0.15))
        {
            shadow = TerrainShadow(shadowFrom, sun, (int)Params2.y, 14.0, 0.0);
        }
        // Sol assombri sous la couronne de chaque arbre proche, pour le ciel comme pour le soleil : son pied est posé.
        if (forest && !isTree && surfaceT < FootFar)
        {
            float2 foot = lerp(1.0, TreeFoot(p, sun), saturate(2.0 - 2.0 * surfaceT / FootFar));
            ao *= foot.x;
            shadow *= foot.y;
        }
        float3 light = SunColor * sunT * shadow;
        float ndl = dot(s.Normal, sun);
        float wrap;
        if (isTree)
        {
            // Diffusion enveloppée : la lumière traverse les bouts de branches ; un peu de lumière transmise à contre-jour.
            wrap = saturate((ndl + 0.35) / 1.35) * lerp(1.0, 0.45, inner) + pow(saturate(dot(toward, sun)), 6.0) * 0.6 * (1.0 - inner);
        }
        else
        {
            // La neige laisse passer un peu de lumière sous sa surface : terminateur adouci. Canopée lointaine au soleil rasant :
            // seules les pointes prennent la lumière.
            wrap = lerp(saturate(ndl), saturate((ndl + 0.25) / 1.25), s.Snow) * (1.0 - 0.45 * s.Canopy);
        }
        float3 direct = s.Albedo / PI * light * wrap;
        if (ndl > 0.0 && !isTree)
        {
            float3 h = normalize(v + sun);
            float spec = DistributionGGX(saturate(dot(s.Normal, h)), s.Roughness) * VisibilitySmith(max(dot(s.Normal, v), 1e-3), ndl, s.Roughness);
            // Reflet : fort sur la neige, la glace et la roche mouillée (lisses), faible sur la roche sèche, presque nul sur l'herbe.
            direct += light * ndl * spec * FresnelSchlick(saturate(dot(v, h)), 0.03.xxx) * lerp(1.4, 0.4, saturate((s.Roughness - 0.42) / 0.43));
            direct += light * s.Snow * SnowGlint(p, s.Normal, v, sun, surfaceT, pixelAngle) * ndl;
        }

        float3 ambient = s.Albedo * Ambient.Load(int3(0, 0, 0)).rgb * (0.55 + 0.45 * s.Normal.y) * ao / PI;
        // Rebond de la lumière sur les pentes enneigées éclairées d'en face.
        ambient += s.Albedo * light * 0.04 * saturate(1.0 - s.Normal.y);
        color = direct + ambient;

        float3 air = AirLight(ro, toward, surfaceT, sun, (int)Params2.w / 3 + 2, Light ? 3 : 4, airT);
        // Lointain granuleux : le voile varie par plaques et par grains, jamais un aplat lisse.
        float grain = 0.86 + 0.28 * ValueNoise(float3(p.xz / 900.0, Time * 0.03)) + (dither - 0.5) * 0.12 * saturate(surfaceT / 15000.0);
        color = color * airT + air * grain;
        o.Velocity = ScreenVelocity(p);
        distance = surfaceT;
        dir = toward;
    }
    else
    {
        distance = 1e6;
        float3 sky = AirLight(ro, rd, -1.0, sun, (int)Params2.w, 0, airT);
        // Disque du soleil (rarement dans le cadre) et étoiles, éteintes par la lumière du ciel.
        float3 sunT = SunTransmittance(ToPlanet(ro), rd, 8);
        float cosSun = dot(rd, sun);
        sky += SunColor * 2000.0 * sunT * smoothstep(cos(SunRadius * 1.15), cos(SunRadius * 0.85), cosSun);
        float night = saturate(1.0 - Luminance(sky) * 400.0);
        sky += Stars(rd) * night * airT;
        float4 veil = HighVeil(ro, rd, sun);
        sky = sky * (1.0 - veil.a) + veil.rgb * veil.a * 0.3;
        color = sky;
        o.Velocity = DirectionVelocity(rd);
        dir = rd;
    }

    // 3. Mer de nuages (sous 4 450 m) et neige soufflée sur les crêtes : marche en volume entre la caméra et le relief.
    float tEnd = surfaceT > 0.0 ? surfaceT : 60000.0;
    float3 skyAmbient = Ambient.Load(int3(0, 0, 0)).rgb;
    int fogSteps = (int)Params2.z;
    float3 fogLight = 0.0;
    float fogT = 1.0;
    {
        float top = 4450.0;
        float t0 = 0.0, t1 = tEnd;
        if (ro.y > top)
        {
            t0 = dir.y < 0.0 ? (top - ro.y) / dir.y : 1e9;
        }
        else if (dir.y > 0.0)
        {
            t1 = min(t1, (top - ro.y) / dir.y);
        }
        t1 = min(t1, 45000.0);
        if (t0 < t1)
        {
            float3 mid = ro + dir * (0.5 * (t0 + t1));
            float3 sunAtFog = SunTransmittance(ToPlanet(float3(mid.x, 4000.0, mid.z)), sun, 6) * SunColor;
            float c = dot(dir, sun);
            float phase = lerp(HenyeyGreenstein(c, -0.15), HenyeyGreenstein(c, 0.72), 0.55);
            float3 fogAmbient = skyAmbient / (4.0 * PI) * 1.6;
            float2 drift = Params1.xy * Time * 6.0;
            float prev = t0;
            [loop]
            for (int i = 0; i < fogSteps; i++)
            {
                float a = (i + dither) / fogSteps;
                float tm = lerp(t0, t1, a * a);
                float ds = tm - prev;
                prev = tm;
                float3 p = ro + dir * tm;
                float4 airCell = AirAt(p.xz);
                float below = airCell.x - p.y;
                if (below <= -60.0)
                {
                    continue;
                }
                float3 q = float3(p.x - drift.x, p.y * 1.6, p.z - drift.y);
                float shape = Fbm(q / 520.0, Light ? 2 : 3);
                float billow = GradientNoise(q / 130.0 + 7.0) * 0.5;
                float cover = saturate((below + 60.0) / 140.0);
                float density = saturate(cover * 1.2 - 0.25 + shape * 1.1 + billow * 0.35 * (1.0 - cover)) * 0.016;
                if (density <= 1e-5)
                {
                    continue;
                }
                float3 sunLight = 0.0;
                if (dot(sunAtFog, 1.0) > 1e-4)
                {
                    // Ombre portée des crêtes sur la mer de nuages, et ombre propre du nuage vers le soleil (deux pas).
                    float self = exp(-density * 60.0 * saturate((below + 60.0) / 200.0) * 2.0);
                    sunLight = sunAtFog * TerrainShadow(p, sun, Light ? 3 : 4, 6.0, 3.5) * self * phase;
                }
                float3 lightHere = sunLight + fogAmbient * (0.35 + 0.65 * saturate(1.0 - below / 300.0));
                float stepT = exp(-density * ds);
                fogLight += fogT * lightHere * (1.0 - stepT);
                fogT *= stepT;
                if (fogT < 0.01)
                {
                    break;
                }
            }
        }
    }

    // Neige soufflée : panaches au ras des crêtes enneigées, à contre-jour surtout.
    float3 driftLight = 0.0;
    float driftT = 1.0;
    {
        float t0 = ro.y > 9300.0 ? 1e9 : 0.0;
        float t1 = min(tEnd, 30000.0);
        if (t0 < t1)
        {
            float c = dot(dir, sun);
            float phase = HenyeyGreenstein(c, 0.75) + 0.05;
            int driftSteps = Light ? 6 : 12;
            float prev = t0;
            float3 sunHigh = SunTransmittance(ToPlanet(float3(ro.x, 7000.0, ro.z)), sun, 6) * SunColor;
            [loop]
            for (int i = 0; i < driftSteps; i++)
            {
                float a = (i + dither) / driftSteps;
                float tm = lerp(t0, t1, a * a);
                float ds = tm - prev;
                prev = tm;
                float3 p = ro + dir * tm;
                if (p.y < 5300.0)
                {
                    continue;
                }
                float4 airCell = AirAt(p.xz);
                if (airCell.y < 0.01)
                {
                    continue;
                }
                float2 wind = normalize(Params1.xy);
                float along = dot(p.xz, wind);
                float across = dot(p.xz, float2(-wind.y, wind.x));
                float streak = saturate(0.5 + Fbm(float3(along / 260.0 - Time * 0.6, across / 45.0, p.y / 60.0), 3) * 1.5);
                float density = airCell.y * exp(-abs(p.y - airCell.z) / 110.0) * streak * 0.003;
                float3 lightHere = sunHigh * TerrainShadow(p, sun, 3, 6.0, 3.0) * phase + skyAmbient / (4.0 * PI);
                float stepT = exp(-density * ds);
                driftLight += driftT * lightHere * (1.0 - stepT);
                driftT *= stepT;
            }
        }
    }

    color = color * fogT + fogLight * airT;
    color = color * driftT + driftLight;
    o.Color = float4(max(color, 0.0), 1.0);
    o.Distance = distance;
    return o;
}
