// Benchmark MAUS, ville : outils communs des reflets (module VilleReflections) : sol mouillé, traînées, vitres. Règles dans PLAN.md,
// « Le sol mouillé ». Fonctions sans état autant que possible : les tests les exécutent sur la carte (VilleRefletsTests).
#ifndef MAUS_VILLE_REFLECTIONS_COMMON_HLSLI
#define MAUS_VILLE_REFLECTIONS_COMMON_HLSLI
#include "ville_water.hlsli"

// Indices de réfraction : l'eau qui couvre le sol et les vitres, le verre sec.
static const float WaterIndex = 1.333;
static const float GlassIndex = 1.5;

// Champ vertical de référence de la table des reflets (33 degrés) : Proj[1][1] = 1 / tan(16,5 degrés). Les longueurs de traînée sont
// des angles : un objectif plus large les raccourcit à l'écran.
static const float ReferenceFocal = 3.3759;

// Fresnel exact d'un dioptre (lumière non polarisée), de l'air vers un milieu d'indice eta : 0,02 de face pour l'eau, 1 en rasant.
float FresnelDielectric(float cosI, float eta)
{
    cosI = saturate(cosI);
    float sin2T = (1.0 - cosI * cosI) / (eta * eta);
    float cosT = sqrt(saturate(1.0 - sin2T));
    float rs = (cosI - eta * cosT) / max(cosI + eta * cosT, 1e-6);
    float rp = (eta * cosI - cosT) / max(eta * cosI + cosT, 1e-6);
    return 0.5 * (rs * rs + rp * rp);
}

// Part d'une surface rugueuse vue sous l'angle NoV que ses propres bosses ne cachent pas (masquage de Smith, microfacettes de GGX,
// alpha = rugosité²) : 1 pour une eau lisse, la moitié environ d'un film d'eau de rugosité 0,5 vu à 85 degrés.
float SmithMasking(float roughness, float NoV)
{
    float a2 = roughness * roughness * roughness * roughness;
    NoV = max(NoV, 1e-4);
    return 2.0 * NoV / (NoV + sqrt(a2 + (1.0 - a2) * NoV * NoV));
}

// Reflet d'une surface d'eau : Fresnel exact avec la normale vue (rides comprises), atténué par la rugosité qui reste sous le pixel.
// Une surface rugueuse vue en rasant perd une partie de son reflet : le masquage de ses microfacettes. L'énergie du lobe n'est pas
// retirée ici : la traînée l'étale déjà, en la gardant.
float WaterReflectance(float NoVRipple, float NoVFlat, float roughness, float eta)
{
    return FresnelDielectric(NoVRipple, eta) * SmithMasking(roughness, NoVFlat);
}

// Écart type d'une traînée le long de la verticale, en part de la hauteur de l'image (champ de 33 degrés), d'après la rugosité lue.
// Table de PLAN.md : 4 % de long (deux écarts types de part et d'autre) à 0,15, 12 % à 0,35 ; presque net sous 0,08 ; au-delà de 0,35,
// une longue trace qui s'efface (StreakKeep).
float StreakSpread(float roughness)
{
    return 0.1 * max(roughness - 0.045, 0.0);
}

// Ce qui reste du reflet d'après la rugosité : tout jusqu'à 0,42, rien au-dessus de 0,62 (sol sec).
float StreakKeep(float roughness)
{
    return 1.0 - smoothstep(0.42, 0.62, roughness);
}

// Part de la traînée longue (la queue du lobe, trois fois plus longue) : nulle pour une flaque calme, qui reste presque nette.
float StreakTail(float roughness)
{
    return 0.3 * smoothstep(0.08, 0.2, roughness);
}

// Plafond de luminance de ce qui est lu dans l'image du sol, comme la première réduction de la route (VilleMirrorChain) : les sources
// plus vives (vasques, feux) y tiennent dans moins d'un pixel et clignotent ; leur reflet est calculé à part (ville_reflections_lamps).
static const float MirrorCap = 40.0;

float3 CapMirror(float3 c)
{
    float luminance = Luminance(c);
    return luminance > MirrorCap ? c * (MirrorCap / luminance) : c;
}

// Écart type d'une traînée en pixels, pour une image haute de height pixels, avec l'objectif du moment.
float StreakSigmaPixels(float roughness, float height)
{
    return StreakSpread(roughness) * height * (Proj[1][1] / ReferenceFocal);
}

// Tache de Gauss d'écarts types radius (pixels, le long de la traînée puis en travers), étirée en traînée par un flou de Gauss :
// sigmaAlong le long, sigmaAcross en travers. local : écart au centre de la tache (le long, en travers), en pixels. 1 au centre de la
// tache nette ; l'énergie est gardée, une traînée plus longue est donc plus faible. Même résultat que la chaîne des traînées, sans ses
// niveaux.
float StreakSpot(float2 local, float2 radius, float sigmaAlong, float sigmaAcross)
{
    float2 r2 = radius * radius;
    float2 s2 = r2 + float2(sigmaAlong * sigmaAlong, sigmaAcross * sigmaAcross);
    return radius.x * radius.y * rsqrt(s2.x * s2.y) * exp(-0.5 * dot(local * local, 1.0 / s2));
}

// Point du sol mouillé vu à un pixel, d'après le G-buffer et la profondeur de la scène (t8). Chaussée et trottoir seulement : normale
// vers le haut, 0,3 m au plus ; toits, rebords, dessus de mobilier et sol sec ne lisent pas l'image du sol.
struct WetGround
{
    float3 World;
    float3 Normal;      // normale vue, rides et grain compris
    float3 View;        // vers la caméra
    float Roughness;
    float Wet;
    float Keep;         // StreakKeep : ce qui reste du reflet selon la rugosité
};

bool ReadWetGround(Texture2D<float4> albedo, Texture2D<float4> normal, int3 pixel, float2 uv, out WetGround ground)
{
    ground = (WetGround)0;
    float depth = SceneDepth.Load(pixel);
    float4 g = normal.Load(pixel);
    if (depth >= 1.0 || g.z <= 0.0)
    {
        return false;
    }

    ground.Normal = DecodeNormal(g.xy);
    ground.World = WorldFromDepth(uv, depth);
    if (ground.Normal.y < 0.5 || ground.World.y > 0.3)
    {
        return false;
    }

    ground.Roughness = albedo.Load(pixel).a;
    ground.Keep = StreakKeep(ground.Roughness);
    ground.Wet = g.z;
    ground.View = normalize(CameraPos - ground.World);
    return ground.Keep > 0.0;
}

// Part d'un sol mouillé qui n'est qu'un film pris dans son grain, d'après la rugosité lue : 0 sur l'eau calme d'une flaque, 1 sur le bitume.
float GrainShare(float roughness)
{
    return smoothstep(0.1, 0.2, roughness);
}

// Frémissement du film d'eau sous les impacts, sur le bitume et les dalles mouillés : la part des ondes du processeur qui incline le
// rayon réfléchi, et sa borne (pente). La traînée d'un néon tremble ; le sol, lui, ne bouge pas. Dans une flaque, les rides sont déjà
// dans la normale de l'eau (MatWaterNormal).
static const float FilmRipple = 0.12;
static const float FilmRippleMost = 0.006;

float3 RippledNormal(float3 normal, float3 world, float roughness)
{
    float film = GrainShare(roughness);
    float2 slope = RippleSlope(world.xz, length(CameraPos - world)) * FilmRipple * film;
    slope = clamp(slope, -FilmRippleMost, FilmRippleMost);
    return normalize(normal - float3(slope.x, 0.0, slope.y));
}

// Part réfléchie par ce point du sol : Fresnel exact de l'eau avec la normale vue, rugosité, part mouillée.
float GroundReflectance(WetGround ground)
{
    float NoV = saturate(dot(ground.Normal, ground.View));
    return WaterReflectance(NoV, saturate(ground.View.y), ground.Roughness, WaterIndex) * ground.Wet * ground.Keep;
}

// Coordonnées d'écran d'un point du monde (caméra courante, décalage de l'anticrénelage compris, comme l'image du sol).
float2 ProjectUV(float3 world)
{
    float4 clip = mul(float4(world, 1.0), ViewProj);
    return clip.xy / max(clip.w, 1e-4) * float2(0.5, -0.5) + 0.5;
}

// Ce que le mouvement d'un reflet a de plus que celui de la surface qui le montre. Sur l'eau calme et les vitres, l'image d'un point est
// derrière la surface, aussi loin que lui (behind). Sur un sol grenu, l'oeil suit les graviers que le reflet allume : cherchés à la place du
// point reflété, ils s'étalaient en hachures, alors qu'une traînée suivie avec le sol ne glisse que le long d'elle-même.
float2 ReflectedVelocity(float3 world, float3 view, float behind, float roughness)
{
    return (ScreenVelocity(world - view * behind) - ScreenVelocity(world)) * (1.0 - GrainShare(roughness));
}

// Point de fuite des verticales sous l'horizon, en coordonnées d'écran homogènes (u w, v w, w) : w nul quand la caméra est horizontale.
float3 NadirPoint()
{
    float4 clip = mul(float4(0.0, -1.0, 0.0, 0.0), ViewProj);
    return float3((clip.x + clip.w) * 0.5, (clip.w - clip.y) * 0.5, clip.w);
}

// Direction d'une traînée en un point de l'image, en pixels, vers le bas : la droite qui joint ce point au point de fuite des
// verticales (le plan d'incidence vu de face). Presque verticale, elle penche à peine quand la caméra lève ou baisse le regard.
float2 StreakDirection(float2 uv, float3 nadir, float2 size)
{
    float2 toward = (nadir.xy - uv * nadir.z) * size;
    float length2 = dot(toward, toward);
    float2 along = length2 > 1e-12 ? toward * rsqrt(length2) : float2(0.0, 1.0);
    return along.y < 0.0 ? -along : along;
}

// Droite de l'horizon à l'écran, pour une image de taille size : hauteur d'un point au-dessus de l'horizon, en pixels, égale à
// dot(float3(uv, 1), résultat). Le rayon d'un pixel monte si et seulement si cette hauteur est positive (caméra perspective).
float3 HorizonLine(float2 size)
{
    float4 r0 = InvViewProj[0];
    float4 r1 = InvViewProj[1];
    float4 r23 = InvViewProj[2] + InvViewProj[3];
    float a = r0.y - CameraPos.y * r0.w;
    float b = r1.y - CameraPos.y * r1.w;
    float c = r23.y - CameraPos.y * r23.w;
    float side = r23.w >= 0.0 ? 1.0 : -1.0;
    float3 horizon = float3(2.0 * a, -2.0 * b, c - a + b) * side;
    return horizon * rsqrt(max(horizon.x * horizon.x / (size.x * size.x) + horizon.y * horizon.y / (size.y * size.y), 1e-20));
}

#endif
