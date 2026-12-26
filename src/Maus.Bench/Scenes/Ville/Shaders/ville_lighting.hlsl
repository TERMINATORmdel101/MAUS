// Benchmark MAUS, ville : éclairage du G-buffer (module VilleLighting). Sources de la zone du point, ombres fixes des lampadaires et des
// vitrines à pénombre variable (PCSS), ombres de contact par marche dans la profondeur vers chaque source, assombrissement des contacts
// (pied des murs, bordures, mobilier) d'après la profondeur et la normale.
#include "ville_lights.hlsli"
#include "ville_contact.hlsli"

Texture2D<float4> GAlbedo : register(t0);
Texture2D<float4> GNormal : register(t1);

// Ombres de contact : pas de la marche, longueur la plus grande, sources marchées au plus par pixel, distance où elles s'effacent.
static const int ContactSteps = 12;
static const float ContactLength = 0.7;
static const int ContactSources = 5;
static const float ContactFar = 36.0;

// Lumières de la ruelle qui ont une vue d'ombre : leur atlas (1024 ou 512 texels à quelques mètres) voit déjà les tuyaux, les câbles et
// la benne. La marche de contact, qui prend tout objet pour épais de 35 cm, n'y garde que le pied des objets : sinon la gaine
// fine le long du mur, vue de biais, assombrissait une large bande de brique sous elle.
static const float AlleyContactLength = 0.2;

// Coin de la chaussée et de la bordure, toujours un peu sombre, même loin où les lectures ne voient plus rien.
float CurbContact(float3 world, float3 n)
{
    float x = abs(world.x);
    float road = StreetShape.x;
    float2 gap = abs(world.zz - LightCrossStreets);
    float curb = step(LightCrossHalf + 0.5, min(gap.x, gap.y));
    float gutter = (road - x) / 0.25;
    float onRoad = step(world.y, 0.05) * step(0.0, gutter) * (1.0 - saturate(gutter));
    float onFace = step(abs(x - road), 0.03) * saturate(1.0 - world.y / StreetShape.y) * step(abs(n.y), 0.5);
    return 1.0 - 0.35 * curb * max(onRoad, onFace * 0.6);
}

// Distance le long du regard de la caméra d'une profondeur de l'image (projection perspective, profondeur 0 au plan proche).
float ViewDistance(float depth)
{
    return Proj._43 / (depth + Proj._33);
}

// Ombre de contact : marche dans la profondeur de l'image, du point vers la source, sur run mètres. Un objet qui passe devant le rayon,
// moins épais que 35 cm derrière sa face vue, l'arrête : pied d'un distributeur, d'une borne, d'un vélo, dessous d'un rebord, coin d'un
// mur. Ce que l'atlas ne voit pas assez finement, et toutes les sources qui n'ont pas d'atlas (enseignes, distributeurs, lanternes).
float ContactShadow(float3 world, float3 n, float3 l, float run, float jitter, float distance)
{
    float3 start = world + n * (0.012 + 0.0004 * distance);
    float shadow = 0.0;
    [loop]
    for (int i = 0; i < ContactSteps; i++)
    {
        float t = (i + jitter) / ContactSteps;
        float3 p = start + l * (t * t * run + 0.01);
        float4 clip = mul(float4(p, 1.0), ViewProj);
        float2 uv = clip.xy / clip.w * float2(0.5, -0.5) + 0.5;
        if (any(uv <= 0.0) || any(uv >= 1.0))
        {
            break;
        }

        float scene = ViewDistance(SceneDepth.Load(int3(uv * Resolution, 0)));
        float gap = clip.w - scene;
        if (gap > 0.015 + 0.0015 * clip.w && gap < 0.35)
        {
            // Plus doux vers le bout de la marche : l'objet qui coupe le rayon loin du point donne une ombre plus floue.
            shadow = 1.0 - 0.45 * t;
            break;
        }
    }

    return 1.0 - shadow;
}

// Part de l'éclat des sources que garde une vitre, en mode normal : les rayons y montrent déjà chaque lampe, à sa place et avec sa forme.
static const float GlassGloss = 0.1;

// À quel point une surface est une vitre mouillée de la rue (MatGlass) : dans une façade et face à la chaussée, noire, trempée et très
// lisse. La poussière éclaircit une vitre et la ternit à la fois : aussi terne que sa couleur le dit, elle reste une vitre. Un mur, une
// tôle, et le mobilier jusqu'à ses filets d'eau gardent tout leur éclat.
float IsGlass(Surface s, float3 world)
{
    float dark = smoothstep(0.06, 0.045, max(s.Albedo.r, max(s.Albedo.g, s.Albedo.b)));
    float dust = saturate((s.Albedo.g - 0.012) / 0.03);
    float dull = s.Roughness - lerp(0.05, 0.14, dust * dust);
    float smooth = smoothstep(0.02, 0.0, dull - lerp(0.035, 0.01, dust)) * (1.0 - s.Metallic);
    float facade = smoothstep(0.4, 0.7, abs(s.Normal.x)) * step(OpeningFaceX, abs(world.x));
    return dark * smooth * smoothstep(0.5, 0.55, s.Wet) * facade;
}

// Une source vue d'un point de l'image, force déjà lue (reach, vers l) : ombre de l'atlas, ombre de contact pour une source qui éclaire
// nettement ce point (au plus ContactSources par pixel, comptées dans contacts), puis la surface.
float3 ResolveSource(VilleLight light, float3 reach, float3 l, float3 albedo, float roughness, float metallic, float3 n, float3 v, float3 world,
    float distance, bool soft, float contactFade, float run, float turn, float jitter, float specularKeep, inout int contacts)
{
    float shadow = 1.0;
    if (light.Kind.y >= 0.0)
    {
        shadow = soft ? SoftShadow((uint)light.Kind.y, world, n, l, light.Kind.w, turn) : LampShadow((uint)light.Kind.y, world, n, l, turn);
    }

    // Ombre de contact : la marche s'arrête avant la source, et avant la vitre d'une vitrine (le verre est dans la profondeur, il ne doit
    // pas ombrer le trottoir devant lui).
    float3 toLight = light.PositionRadius.xyz - world;
    float span = length(toLight) - light.Kind.z - 0.1;
    if (light.Kind.x > 1.5)
    {
        span = min(span, abs(light.Shape.x - world.x) / max(abs(l.x), 1e-3) - 0.08);
    }

    float strength = dot(reach, float3(0.2126, 0.7152, 0.0722)) * dot(n, l) * dot(albedo, 0.333);
    if (contactFade > 0.0 && contacts < ContactSources && shadow > 0.02 && span > 0.05 && strength > 0.0015)
    {
        shadow *= lerp(1.0, ContactShadow(world, n, l, min(run, span), jitter, distance), contactFade);
        contacts++;
    }

    // Même part de brillance pour toutes les sortes (WetSpecular) : le reflet net de la vasque, des tubes et des vitrines est celui
    // de la passe 6.
    return ShadeDirectKeep(albedo, metallic, roughness, n, v, l, reach * shadow, specularKeep);
}

// Lumière reçue en un point de l'image : comme ShadeLightsFull, avec les ombres douces de l'atlas et les ombres de contact des sources
// qui comptent (les plus fortes de la zone d'abord) ; près de la ruelle, ses lumières après celles de la zone.
float3 ShadeResolve(float3 albedo, float roughness, float metallic, float3 n, float3 world, float distance, float occlusion, float2 pixel, float specularKeep)
{
    float3 v = normalize(CameraPos - world);
    float3 color = CityAmbient(albedo, n) * occlusion;
    uint2 cell = LightCellAt(world);
    float turn = PixelNoise(pixel + 31.0) * TAU;
    float jitter = PixelNoise(pixel + 77.0);
    // Module0 : réglage d'essai (MAUS_VILLE_LUMIERES_SANS), x sans ombres douces, y sans ombres de contact.
    bool soft = !Light && Module0.x < 0.5;
    float contactFade = Light || Module0.y > 0.5 ? 0.0 : saturate((ContactFar - distance) / 8.0);
    int contacts = 0;
    float3 direct = 0.0;
    [loop]
    for (uint i = 0; i < cell.y; i++)
    {
        VilleLight light = Lights[CellLights[cell.x + i]];
        float3 l;
        float3 reach = LightReach(light, world, l);
        if (dot(reach, reach) > 1e-12 && dot(n, l) > 0.0)
        {
            float gloss = PanelRoughness(light, world, roughness);
            direct += ResolveSource(light, reach, l, albedo, gloss, metallic, n, v, world, distance, soft, contactFade, ContactLength, turn, jitter, specularKeep, contacts);
        }
    }

    if (NearAlley(world))
    {
        uint first = AlleyLightFirst();
        [loop]
        for (uint k = 0; k < AlleyLightCount; k++)
        {
            VilleLight light = Lights[first + k];
            float3 l;
            float3 reach = AlleyLightReach(light, world, l);
            if (dot(reach, reach) > 1e-12 && dot(n, l) > 0.0)
            {
                float run = light.Kind.y >= 0.0 ? AlleyContactLength : ContactLength;
                float gloss = PanelRoughness(light, world, roughness);
                direct += ResolveSource(light, reach, l, albedo, gloss, metallic, n, v, world, distance, soft, contactFade, run, turn, jitter, specularKeep, contacts);
            }
        }
    }

    return color + direct * lerp(1.0, occlusion, 0.6);
}

float4 ResolvePS(FullscreenOut input) : SV_Target
{
    int3 pixel = int3(input.Position.xy, 0);
    float depth = SceneDepth.Load(pixel);
    if (depth >= 1.0)
    {
        return 0.0;
    }

    Surface s = UnpackSurface(GAlbedo.Load(pixel), GNormal.Load(pixel));
    float3 world = WorldFromDepth(input.UV, depth);
    float distance = length(world - CameraPos);

    // Sur un sol mouillé, la couche du fond seulement (WetSpecular) : le reflet net vient de la passe 6.
    float roughness;
    float specularKeep;
    WetSpecular(s.Roughness, s.Wet, s.Normal.y, roughness, specularKeep);
    if (!Light)
    {
        specularKeep *= lerp(1.0, GlassGloss, IsGlass(s, world));
    }

    float occlusion = ContactOcclusion(input.Position.xy, world, s.Normal, distance, 0.45) * CurbContact(world, s.Normal);
    return float4(ShadeResolve(s.Albedo, roughness, s.Metallic, s.Normal, world, distance, occlusion, input.Position.xy, specularKeep), 1.0);
}
