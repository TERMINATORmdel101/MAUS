// Benchmark MAUS, ville : gouttes qui tombent (module VilleRain). Position d'après le temps seul, calculée sur la carte en passe 8, quand
// les lumières de la rue sont posées : chaque goutte prend la lumière des sources qui la touchent, selon l'angle sous lequel on la voit.
// Stries nettes à la mise au point, larges et floues tout près de l'objectif. Points d'impact sur tout ce qui regarde le ciel, et
// gouttelettes projetées.
#include "ville_rain_light.hlsli"

struct Drop
{
    float4 PositionLength;      // position (xyz), demi-longueur de la strie (w)
    float4 DirectionStrength;   // sens de la chute (xyz), force (w), zéro si la goutte ne se voit pas
    float4 LightDiameter;       // lumière renvoyée vers l'objectif (rgb), diamètre en mètres (w)
};

RWStructuredBuffer<Drop> DropsOut : register(u0);
RWStructuredBuffer<float4> HitsOut : register(u0);
StructuredBuffer<Drop> Drops : register(t0);
StructuredBuffer<float4> Hits : register(t1);
StructuredBuffer<float4> DripSources : register(t2);
Texture2D<float> Shelter : register(t3);
Texture2D<float4> BlurWide : register(t4);
Texture2D<float4> HitNormal : register(t6);   // calcul des impacts, puis éclaboussures
Texture2D<float4> BlurNear : register(t7);

static const float Gravity = 9.81;

// Calculs (SimulateCS, SimulateHitsCS). Module0 : gouttes, fin du groupe proche, fin du groupe moyen, filets. Module1 : chemin du vent
// (x, z), vitesse de la caméra (x, z). Module2 : impacts tirés par la carte, lumières de la ruelle, demi-pose (s), impacts du carré
// proche (les premiers). Module3 : la ruelle, x de début et de fin, z de début et de fin.

// Ce qu'une goutte montre en plus des sources : comme une petite lentille, presque tout ce qui l'entoure, pas seulement le point derrière
// elle. Moyenne de l'image floue sur un large voisinage, en adoucissant les sources très vives (déjà comptées par RainLight).
float3 SurroundLight(float2 uv)
{
    float2 reach = float2(0.05 * Resolution.y * InvResolution.x, 0.05);
    float3 sum = BlurWide.SampleLevel(LinearClamp, uv, 0.0).rgb * 2.0;
    sum += BlurWide.SampleLevel(LinearClamp, uv + float2(reach.x, 0.0), 0.0).rgb;
    sum += BlurWide.SampleLevel(LinearClamp, uv - float2(reach.x, 0.0), 0.0).rgb;
    sum += BlurWide.SampleLevel(LinearClamp, uv + float2(0.0, reach.y), 0.0).rgb;
    sum += BlurWide.SampleLevel(LinearClamp, uv - float2(0.0, reach.y), 0.0).rgb;
    sum /= 6.0;
    return sum / (1.0 + Luminance(sum) * 2.0);
}

// Part de l'image alentour dans la couleur d'une goutte : une goutte montre, renversé et minuscule, ce qui est derrière elle ; la
// moyenne floue de l'image en tient lieu. Sans effet visible devant un mur sombre (c'est le but), et jamais un gris égal partout.
static const float SurroundShare = 0.25;

// Gain d'image sur la lumière des sources renvoyée par une goutte. RainLight et RainPhase sont à l'échelle physique : 1 donne, pour une
// pose de 1/48 s, des gouttes à peine visibles même dans le cône d'un lampadaire (vrai sur une image de film, trop discret pour un
// benchmark). 4 garde la règle : visibles à contre-jour près des lampes et des phares, invisibles devant une façade sombre.
static const float DropLightScale = 4.0;

// Vitesse limite d'après le diamètre (formule d'Atlas et al., 1973).
float TerminalSpeed(float diameterMm)
{
    return max(9.65 - 10.3 * exp(-0.6 * diameterMm), 1.0);
}

Drop HiddenDrop()
{
    Drop drop = (Drop)0;
    return drop;
}

uint AlleyCount()
{
    return (uint)Module2.y;
}

float HalfPose()
{
    return Module2.z;
}

Drop FallingDrop(uint i)
{
    // Trois groupes, chacun dans sa boîte posée devant la caméra, dans le sens du regard ; ils se relaient en fondu selon la distance.
    // Le groupe proche commence à 60 cm de l'objectif et n'est complet qu'à 2 m : plus près, une goutte n'est qu'une grande tache, et
    // plusieurs à la fois se voyaient avant la rue.
    float3 box;
    float ahead;
    float2 fadeIn;
    float2 fadeOut;
    float weight;
    if (i < (uint)Module0.y)
    {
        box = float3(9.0, 6.0, 9.0);
        ahead = 4.0;
        fadeIn = float2(0.6, 2.2);
        fadeOut = float2(7.0, 8.6);
        weight = 1.0;
    }
    else if (i < (uint)Module0.z)
    {
        box = float3(32.0, 16.0, 32.0);
        ahead = 17.5;
        fadeIn = float2(6.5, 8.5);
        fadeOut = float2(27.0, 33.5);
        weight = 1.0;
    }
    else
    {
        box = float3(84.0, 38.0, 84.0);
        ahead = 58.0;
        fadeIn = float2(26.0, 32.0);
        fadeOut = float2(82.0, 100.0);
        weight = 1.6;
    }

    float2 centre = CameraPos.xz + ViewAhead() * ahead;
    float3 origin = float3(centre.x - box.x * 0.5, 0.0, centre.y - box.z * 0.5);

    // Beaucoup de petites gouttes, peu de grosses (répartition de type Marshall-Palmer).
    float diameterMm = clamp(0.7 - log(1.0 - RainRandom(i, 1u) * 0.995) * 0.8, 0.7, 5.5);
    float speed = TerminalSpeed(diameterMm);
    // Écart propre à chaque goutte autour du vent : les petites, plus lentes, sont plus déviées par les remous. Au plus 8 degrés pour
    // les plus petites, 4 pour les grosses, qui sont celles qu'on voit : un seul vent par zone, pas des hachures dans tous les sens.
    float2 drift = (float2(RainRandom(i, 2u), RainRandom(i, 3u)) - 0.5) * (0.6 + 0.9 / diameterMm);
    float3 start = float3(RainRandom(i, 4u), RainRandom(i, 5u), RainRandom(i, 6u)) * box;
    float3 travelled = float3(Module1.x + drift.x * Time, -speed * Time, Module1.y + drift.y * Time);
    float3 position = origin + frac((start + travelled - origin) / box) * box;

    float distance = length(position - CameraPos);
    float fade = smoothstep(fadeIn.x, fadeIn.y, distance) * (1.0 - smoothstep(fadeOut.x, fadeOut.y, distance));
    float4 clip = mul(float4(position, 1.0), ViewProjNoJitter);
    // Sous un store, un balcon ou une corniche, il ne pleut pas.
    if (fade <= 0.0 || clip.w < 0.1 || abs(clip.x) > clip.w * 1.25 || abs(clip.y) > clip.w * 1.5 || position.y < ShelterHeight(Shelter, position.xz))
    {
        return HiddenDrop();
    }

    float3 light = RainLight(position, AlleyCount());
    if (dot(light, light) < 1e-10)
    {
        return HiddenDrop();
    }

    // La pose voit la goutte bouger par rapport à la caméra. Une goutte oscille en tombant : son éclat change un peu d'une goutte à
    // l'autre ; le reste de la variété vient de la physique (taille au carré, distance aux sources, angle).
    float3 velocity = float3(Weather.z + drift.x - Module1.z, -speed, Weather.w + drift.y - Module1.w);
    float pace = length(velocity);
    float glint = 0.75 + 0.5 * RainRandom(i, 9u);
    Drop drop;
    drop.PositionLength = float4(position, pace * HalfPose());
    drop.DirectionStrength = float4(velocity / pace, fade * weight * glint * Weather.x);
    drop.LightDiameter = float4(light, diameterMm * 0.001);
    return drop;
}

// Filets : l'eau qui tombe du bas des enseignes, des lampadaires, des stores et des balcons, avec une vraie chute libre.
void DripState(float4 source, uint index, out float fallTime, out float clockTime, out float groundY)
{
    float period = source.w;
    clockTime = frac(Time / period + RainRandom(index, 11u)) * period;
    groundY = GroundHeight(source.x);
    fallTime = sqrt(max(source.y - groundY, 0.0) * 2.0 / Gravity);
}

Drop DrippingDrop(uint index)
{
    float4 source = DripSources[index];
    float fallTime, clockTime, groundY;
    DripState(source, index, fallTime, clockTime, groundY);
    float3 position = float3(source.x, source.y - 0.5 * Gravity * clockTime * clockTime, source.z);
    float distance = length(position - CameraPos);
    float4 clip = mul(float4(position, 1.0), ViewProjNoJitter);
    if (clockTime >= fallTime || distance > 45.0 || clip.w < 0.1 || abs(clip.x) > clip.w * 1.25 || abs(clip.y) > clip.w * 1.5)
    {
        return HiddenDrop();
    }

    float3 light = RainLight(position, AlleyCount());
    float speed = max(Gravity * clockTime, 0.6);
    float3 velocity = float3(-Module1.z, -speed, -Module1.w);
    float pace = length(velocity);
    // Grosseur et éclat propres à chaque filet (une goutte de bord fait 3 à 5,5 mm) : pas des baguettes toutes pareilles.
    Drop drop;
    drop.PositionLength = float4(position, pace * HalfPose());
    drop.DirectionStrength = float4(velocity / pace, lerp(1.0, 1.8, RainRandom(index, 13u)) * (1.0 - smoothstep(30.0, 45.0, distance)));
    drop.LightDiameter = float4(light, lerp(0.003, 0.0055, RainRandom(index, 14u)));
    return drop;
}

[numthreads(256, 1, 1)]
void SimulateCS(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x;
    uint drops = (uint)Module0.x;
    if (i < drops)
    {
        DropsOut[i] = FallingDrop(i);
    }
    else if (i < drops + (uint)Module0.w)
    {
        DropsOut[i] = DrippingDrop(i - drops);
    }
}

// ---------------------------------------------------------------------------------------------------------------
// Impacts
// ---------------------------------------------------------------------------------------------------------------

// Un point vu par la caméra : 0 devant la scène (dans l'air), 1 caché par elle, 2 hors de l'image.
int ProbeAir(float3 p, out int2 pixel)
{
    float4 clip = mul(float4(p, 1.0), ViewProjNoJitter);
    pixel = int2(0, 0);
    if (clip.w < 0.1 || abs(clip.x) > clip.w || abs(clip.y) > clip.w)
    {
        return 2;
    }

    float2 uv = clip.xy / clip.w * float2(0.5, -0.5) + 0.5;
    pixel = int2(min(uv * Resolution, Resolution - 1.0));
    float depth = SceneDepth.Load(int3(pixel, 0));
    if (depth >= 1.0)
    {
        return 0;
    }

    float3 scene = WorldFromDepth(uv, depth);
    float far = length(p - CameraPos);
    return length(scene - CameraPos) < far - (0.01 + 0.003 * far) ? 1 : 0;
}

// La pluie tombe à la verticale : en (x, z), elle touche la première surface rencontrée en descendant. On la cherche dans la profondeur
// de l'image, du haut vers le bas, puis par dichotomie. Elle n'est gardée que si la caméra la voit et si elle regarde le ciel : dessus
// du distributeur, bordure, rebord, store, trottoir ou chaussée. Ce qui est à l'abri sous un store ne reçoit rien.
bool VisibleTop(float2 xz, float top, out float3 surface)
{
    surface = float3(xz.x, 0.0, xz.y);
    const int steps = 14;
    float above = top;
    int2 pixel;
    [loop]
    for (int s = 0; s <= steps; s++)
    {
        float y = lerp(top, -0.06, s / (float)steps);
        // Hors de l'image, le haut de la colonne compte comme de l'air : on descend jusqu'à ce qu'elle entre dans l'image.
        int state = ProbeAir(float3(xz.x, y, xz.y), pixel);
        if (state == 1 && s == 0)
        {
            return false;
        }

        if (state == 1)
        {
            float lo = y;
            float hi = above;
            [unroll]
            for (int k = 0; k < 6; k++)
            {
                float mid = 0.5 * (lo + hi);
                if (ProbeAir(float3(xz.x, mid, xz.y), pixel) == 1)
                {
                    lo = mid;
                }
                else
                {
                    hi = mid;
                }
            }

            int state2 = ProbeAir(float3(xz.x, lo, xz.y), pixel);
            float2 uv = (pixel + 0.5) * InvResolution;
            float3 scene = WorldFromDepth(uv, SceneDepth.Load(int3(pixel, 0)));
            float3 n = DecodeNormal(HitNormal.Load(int3(pixel, 0)).xy);
            float range = length(scene - CameraPos);
            if (state2 != 1 || n.y < 0.6 || length(scene - float3(xz.x, lo, xz.y)) > 0.05 + 0.012 * range)
            {
                return false;
            }

            surface = float3(xz.x, scene.y, xz.y);
            return true;
        }

        above = y;
    }

    return false;
}

// Impacts tirés d'après le temps et posés dans le monde : ils ne glissent pas quand la caméra avance. Trois groupes de plus en plus
// étendus : un carré devant la caméra, où qu'elle regarde, où l'impact se pose sur ce qu'il touche vraiment (VisibleTop) ; puis deux
// bandes de façade à façade le long de la rue, au sol ; trois seizièmes des autres tombent dans la ruelle (cachés par les murs tant
// que la caméra est dans la rue). La densité reste forte près de la caméra, sans gaspiller au loin.
[numthreads(256, 1, 1)]
void SimulateHitsCS(uint3 id : SV_DispatchThreadID)
{
    uint i = id.x;
    uint hits = (uint)Module2.x;
    if (i < hits)
    {
        float period = lerp(0.55, 0.8, RainRandom(i, 21u));
        float clock = Time / period + RainRandom(i, 22u);
        uint cycle = (uint)floor(clock);
        uint seed = i * 7919u + cycle * 104729u;
        float x;
        float z;
        float y;
        // Le carré proche : 16 m de côté, 8 m devant la caméra, de ses pieds à 16 m devant elle et assez large pour couvrir les
        // traînées des enseignes d'en face quand elle regarde de biais ; 155 impacts par mètre carré et par cycle, sous une averse.
        uint nearHits = (uint)Module2.w;
        uint rest = hits - nearHits;
        uint j = i - nearHits;
        bool near = i < nearHits;
        if (near)
        {
            const float side = 16.0;
            float2 corner = CameraPos.xz + ViewAhead() * 8.0 - side * 0.5;
            x = corner.x + frac((RainRandom(seed, 24u) * side - corner.x) / side) * side;
            z = corner.y + frac((RainRandom(seed, 23u) * side - corner.y) / side) * side;
        }
        else if (j >= rest * 13u / 16u)
        {
            x = lerp(Module3.x, Module3.y, RainRandom(seed, 24u));
            z = lerp(Module3.z, Module3.w, RainRandom(seed, 23u));
        }
        else
        {
            float span = j < rest * 7u / 16u ? 40.0 : 120.0;
            float baseZ = CameraPos.z - 1.0;
            z = baseZ + frac((RainRandom(seed, 23u) * span - baseZ) / span) * span;
            x = lerp(-StreetShape.w, StreetShape.w, RainRandom(seed, 24u));
        }

        y = GroundHeight(x);
        float age = ShelterHeight(Shelter, float2(x, z)) > 0.0 ? 2.0 : frac(clock);
        if (near)
        {
            float3 surface;
            if (VisibleTop(float2(x, z), 4.5, surface))
            {
                y = surface.y;
                age = frac(clock);
            }
            else
            {
                age = 2.0;
            }
        }

        HitsOut[i] = float4(x, y, z, age);
    }
    else if (i < hits + (uint)Module0.w)
    {
        uint index = i - hits;
        float4 source = DripSources[index];
        float fallTime, clockTime, groundY;
        DripState(source, index, fallTime, clockTime, groundY);
        HitsOut[i] = float4(source.x, groundY, source.z, clockTime >= fallTime ? (clockTime - fallTime) / 0.6 : 2.0);
    }
}

// ---------------------------------------------------------------------------------------------------------------
// Stries
// ---------------------------------------------------------------------------------------------------------------

struct StreakPixel
{
    float4 Position : SV_Position;
    noperspective float2 Local : TEXCOORD0;       // en travers et le long, de -1 à 1
    nointerpolation float4 Color : COLOR0;       // couleur déjà multipliée par la force (rgb), opacité (a)
    nointerpolation float4 Shape : COLOR1;       // longueur du cœur sur la largeur, flou (0 net, 1 tache), ondulations, phase
};

// Dessin des stries. Module0 : mise au point (m), diamètre du cercle de confusion à l'infini (pixels de l'image), 0 si l'image
// reste nette (caméra imposée).
float Confusion(float distance)
{
    return Module0.y * abs(distance - Module0.x) / max(distance, 0.05);
}

StreakPixel StreakVS(uint vertex : SV_VertexID, uint instance : SV_InstanceID)
{
    StreakPixel o = (StreakPixel)0;
    o.Position = float4(0.0, 0.0, -1.0, 1.0);
    Drop drop = Drops[instance];
    float strength = drop.DirectionStrength.w;
    if (strength <= 0.0)
    {
        return o;
    }

    // Après l'anticrénelage : sans le décalage sous-pixel, sinon les stries tremblent.
    float halfLength = drop.PositionLength.w;
    float3 centre = drop.PositionLength.xyz;
    float3 along = drop.DirectionStrength.xyz * halfLength;
    float4 a = mul(float4(centre - along, 1.0), ViewProjNoJitter);
    float4 b = mul(float4(centre + along, 1.0), ViewProjNoJitter);
    if (a.w < 0.05 || b.w < 0.05)
    {
        return o;
    }

    float2 pixels = (b.xy / b.w - a.xy / a.w) * 0.5 * Resolution;
    float lengthPixels = max(length(pixels), 0.001);
    float2 direction = pixels / lengthPixels;
    float2 side = float2(-direction.y, direction.x);

    // Largeur vraie de la goutte, plus le cercle de confusion de l'objectif : tout près, une goutte devient une grande tache pâle.
    // Au moins 1,3 pixel, sinon la strie scintille : la lumière baisse d'autant.
    float distance = 0.5 * (a.w + b.w);
    float diameter = drop.LightDiameter.w;
    float truePixels = diameter * PixelsPerMeter(distance);
    float blur = min(Confusion(distance), 160.0 * Resolution.y / 1440.0);
    float widthPixels = max(truePixels + blur, 1.3);

    float2 corner = RainQuad[vertex];
    float4 clip = corner.y < 0.0 ? a : b;
    float2 offset = (side * corner.x * widthPixels * 0.5 + direction * corner.y * widthPixels * 0.5) * 2.0 * InvResolution;
    clip.xy += offset * clip.w;
    o.Position = clip;
    o.Local = corner;

    // Une goutte ne couvre un point de l'image qu'une partie de la pose : sa lumière s'étale sur toute la strie, puis sur la tache du flou.
    float2 ndc = (a.xy / a.w + b.xy / b.w) * 0.5;
    float2 uv = ndc * float2(0.5, -0.5) + 0.5;
    float3 light = drop.LightDiameter.rgb * DropLightScale + SurroundLight(uv) * SurroundShare;
    // Un éclat isolé (grosse goutte juste devant une lampe) ferait un point blanc qui saute d'une image à l'autre : genou doux sur les
    // plus vives, qui restent les plus claires sans crever l'image.
    light /= 1.0 + Luminance(light) / 60.0;
    // Part de la pose pendant laquelle la goutte couvre un point de la strie (son diamètre sur son chemin), puis part de sa lumière
    // qui reste dans la largeur floue : la luminance d'un point de la strie est celle de la goutte fois ces deux parts, sans autre
    // facteur. Une goutte au cœur du cône d'un lampadaire donne environ 0,1 à 0,3 à la mise au point, une goutte devant un mur sombre
    // moins de 0,001 : invisible, comme sur une vraie image.
    float share = diameter / (2.0 * halfLength + diameter);
    float spread = (truePixels * (lengthPixels + truePixels)) / (widthPixels * (lengthPixels + widthPixels));
    // Les gouttes des deux premiers mètres, larges et floues, seraient invisibles à cette échelle ; sur un film on les devine comme des
    // traînées pâles devant les lumières : gain de 1,5 au plus près, 1 au-delà de 4 m.
    float nearGain = lerp(1.5, 1.0, smoothstep(0.8, 4.0, distance));
    float force = share * saturate(spread) * strength * nearGain;
    // Une goutte claire laisse presque tout passer : l'opacité reste faible, la lumière s'ajoute.
    o.Color = float4(light * force, saturate(force));
    uint seed = instance * 2654435761u;
    float sharp = saturate(truePixels / widthPixels);
    o.Shape = float4(lengthPixels / widthPixels, 1.0 - sharp, lengthPixels > 24.0 && sharp > 0.4 ? 3.0 + 7.0 * RainRandom(seed, 7u) : 0.0, 6.28 * RainRandom(seed, 8u));
    return o;
}

float4 StreakPS(StreakPixel input) : SV_Target
{
    // Capsule : un segment de la longueur de la strie, élargi de la largeur. Nette, le profil d'une goutte. Floue, celui d'une tache ronde
    // qui a glissé pendant la pose : bombé en travers, et montant sur toute une largeur à chaque bout. Égale d'un bord à l'autre et coupée
    // à ses bouts, elle se lisait comme une baguette de verre pâle devant le ciel. Plus elle est floue, plus elle s'efface.
    float core = input.Shape.x;
    float halfSpan = 0.5 * (core + 1.0);
    float2 p = float2(input.Local.x * 0.5, input.Local.y * halfSpan);
    float d = length(float2(p.x, max(abs(p.y) - core * 0.5, 0.0))) * 2.0;
    float sharpProfile = pow(saturate(1.0 - d), 1.6) * 2.2;
    float dome = saturate(1.0 - input.Local.x * input.Local.x);
    float ends = smoothstep(0.0, 1.0, (halfSpan - abs(p.y)) / min(halfSpan, 1.6));
    float softProfile = dome * dome * ends * lerp(1.1, 0.5, smoothstep(0.7, 1.0, input.Shape.y));
    float shape = lerp(sharpProfile, softProfile, smoothstep(0.2, 0.8, input.Shape.y));
    // Une goutte qui tombe oscille : sa strie porte de petits renflements clairs, pas une ligne égale.
    float beads = input.Shape.z > 0.0 ? 0.75 + 0.25 * sin(input.Local.y * input.Shape.z * 3.14159 + input.Shape.w) : 1.0;
    return input.Color * shape * beads;
}

// ---------------------------------------------------------------------------------------------------------------
// Éclaboussures : la couronne à l'impact, puis des gouttelettes projetées
// ---------------------------------------------------------------------------------------------------------------

struct SplashPixel
{
    float4 Position : SV_Position;
    float2 Local : TEXCOORD0;                // couronne : en rayons, y = 0 au sol ; gouttelette : en pixels
    nointerpolation float4 Color : COLOR0;   // lumière (rgb) ; couronne : aplatissement de son ouverture vue d'ici (a)
    nointerpolation float4 Shape : COLOR1;   // couronne : rayon de l'ouverture, hauteur, taille d'un pixel, tirage ; gouttelette : demi-longueur
};

// Éclaboussures. Module0 : x = durée de vie d'un impact (s), y = force, z = nombre d'impacts tirés avant les filets (0 : aucun filet),
// w = lumières de la ruelle.

// Une couronne d'eau est translucide : elle renvoie la lumière des sources qui la touchent, à moitié teintée par le sol qu'on voit au
// travers, et un peu de ce que l'eau renvoie déjà à cet endroit (la traînée d'un néon ou d'une lampe). Nette sous une lampe, colorée près
// d'une enseigne, presque rien sur le bitume sombre : du sel blanc partout se lisait comme de petits caractères.
static const float SplashLightScale = 0.32;
static const float SplashReflected = 1.2;

float3 SplashLight(float3 world, float4 clip)
{
    float2 uv = clip.xy / clip.w * float2(0.5, -0.5) + 0.5;
    float3 here = BlurNear.SampleLevel(LinearClamp, uv, 0.0).rgb;
    here /= 1.0 + Luminance(here) * 0.5;
    float3 through = clamp(here / max(Luminance(here), 1e-3), 0.3, 2.0);
    float3 light = RainLight(world + float3(0.0, 0.05, 0.0), (uint)Module0.w) * lerp(1.0, through, 0.5) * SplashLightScale;
    light /= 1.0 + Luminance(light) * 0.4;
    return light + here * SplashReflected + SurroundLight(uv) * 0.05;
}

// Part des impacts de pluie qui font une couronne visible : les autres ne se voient que par leurs anneaux dans l'eau. Toutes ensemble
// et toutes pareilles, elles semaient le sol de paillettes de même taille de 1 à 30 m ; avec des tailles au carré du tirage, un éclat
// propre et la couleur du reflet, presque la moitié peut se montrer : sous une grosse averse, une flaque éclairée pétille.
static const float CrownShare = 0.45;

bool CrownShown(float4 hit, bool drip)
{
    return drip || RainRandom(HashU(asuint(hit.x) ^ asuint(hit.z)), 5u) <= CrownShare;
}

// Une couronne de goutte de pluie fait 2 à 5 cm de large avec ses gouttelettes et dure un peu plus d'un dixième de seconde ; celle d'une
// goutte tombée d'un store, plus grosse, 6 à 11 cm.
static const float CrownLife = 0.14;

// Part de l'eau d'une flaque où les couronnes de la pluie s'effacent : là, une goutte fait un rond (WaterRings, ville_rain_ground.hlsl), et
// l'eau doit rester un miroir. Le canal mouillé du G-buffer n'est plein que dans l'eau (MatFlood).
bool OnWater(float3 world)
{
    float4 clip = mul(float4(world, 1.0), ViewProjNoJitter);
    float2 uv = clip.xy / max(clip.w, 0.1) * float2(0.5, -0.5) + 0.5;
    return all(uv > 0.0) && all(uv < 1.0) && HitNormal.Load(int3(int2(uv * Resolution), 0)).z > 0.985;
}

SplashPixel CrownVS(uint vertex : SV_VertexID, uint instance : SV_InstanceID)
{
    SplashPixel o = (SplashPixel)0;
    o.Position = float4(0.0, 0.0, -1.0, 1.0);
    float4 hit = Hits[instance];
    bool drip = Module0.z > 0.0 && instance >= (uint)Module0.z;
    float life = drip ? 0.6 : Module0.x;
    float age = hit.w * life / (drip ? 0.16 : CrownLife);
    float distance = length(hit.xyz - CameraPos);
    float reach = drip ? 45.0 : 20.0;
    if (age >= 1.0 || distance > reach || !CrownShown(hit, drip) || (!drip && OnWater(hit.xyz)))
    {
        return o;
    }

    uint seed = HashU(asuint(hit.x) ^ asuint(hit.z));
    // Tailles très inégales (beaucoup de petites, quelques grosses), éclat propre à chaque couronne : deux impacts voisins ne se
    // ressemblent pas.
    float size = drip ? lerp(0.030, 0.055, RainRandom(seed, 1u)) : lerp(0.010, 0.030, pow(RainRandom(seed, 1u), 1.7));
    float pixel = 1.0 / (size * PixelsPerMeter(distance));

    // Le dessin tient dans un rayon de la couronne, plus la marge où il s'adoucit.
    float2 local = RainQuad[vertex];
    local = float2(local.x * (1.0 + 1.5 * pixel), local.y < 0.0 ? -1.5 * pixel : 1.35 + 1.5 * pixel);
    float3 toCamera = CameraPos - hit.xyz;
    float3 right = normalize(float3(toCamera.z, 0.0, -toCamera.x));
    o.Position = mul(float4(hit.xyz + (right * local.x + float3(0.0, local.y, 0.0)) * size, 1.0), ViewProjNoJitter);
    o.Local = local;
    float4 foot = mul(float4(hit.xyz, 1.0), ViewProjNoJitter);

    // Au-delà d'une quinzaine de mètres, une couronne de deux centimètres ne se voit plus : seuls les filets des stores vont plus loin. La
    // plupart se devinent à peine, quelques-unes attrapent la lumière : toutes du même éclat, elles semaient le trottoir de grains de sel.
    float glow = drip ? lerp(0.5, 1.4, RainRandom(seed, 2u)) : lerp(0.12, 1.5, pow(RainRandom(seed, 2u), 2.2));
    float fade = (1.0 - age * age) * (1.0 - smoothstep(reach * 0.45, reach, distance)) * glow;
    o.Color = float4(SplashLight(hit.xyz, foot) * fade * Module0.y, clamp(toCamera.y / distance, 0.12, 1.0));
    // Elle s'ouvre vite, monte, puis retombe en s'évasant.
    o.Shape = float4(lerp(0.22, 0.8, sqrt(age)), 0.8 * sin(3.14159 * pow(age, 0.6)) + 0.05, pixel, (float)(seed & 0xFFFFu));
    return o;
}

float4 CrownPS(SplashPixel input) : SV_Target
{
    float2 q = input.Local;
    float mouth = input.Shape.x;
    float height = input.Shape.y;
    float pixel = input.Shape.z;
    uint seed = (uint)input.Shape.w;

    // Rien de plus fin que le pixel : posé après l'anticrénelage, un trait d'un pixel ferait un signe d'écriture sur le sol.
    float soft = max(0.12, 0.8 * pixel);

    // Une gerbe évasée et translucide, plus dense au pied, sans contour : en un cinquantième de seconde, l'eau bouge de toute sa taille.
    float lean = (RainRandom(seed, 66u) - 0.5) * 0.5;
    float x = q.x - lean * q.y;
    float wall = max(mouth * lerp(0.45, 0.8, saturate(q.y / height)), soft);
    float rise = saturate(q.y / soft + 0.5) * saturate((height + soft - q.y) / (height + soft));
    float sum = exp(-x * x / (wall * wall)) * rise * 0.85;

    // De tout près seulement (les gros filets des stores), la lèvre de la couronne se devine : une ellipse très plate vue d'aussi bas, plus
    // claire d'un côté que de l'autre. Plus loin, ses deux bords feraient deux tirets l'un sur l'autre : un signe, pas de l'eau.
    float near = smoothstep(0.13, 0.05, pixel);
    if (near > 0.0)
    {
        float2 e = float2(x, (q.y - height) / input.Color.a);
        float around = max(length(e), 1e-3);
        float off = (around - mouth) * around / max(length(float2(e.x, e.y / input.Color.a)), 1e-3);
        sum += near * exp(-off * off / (soft * soft)) * (0.35 + 0.25 * e.x / around * (lean > 0.0 ? 1.0 : -1.0));
    }

    // Quatre gouttelettes qui s'en détachent et retombent ; de loin, leurs points séparés se liraient comme de l'écriture.
    float age = saturate((mouth - 0.22) / 0.58);
    age *= age;
    [unroll]
    for (uint i = 0u; i < 4u; i++)
    {
        float out_ = RainRandom(seed + i, 61u) * 2.0 - 1.0;
        float up = lerp(0.5, 1.5, RainRandom(seed + i, 62u));
        float2 miss = q - float2(out_ * (mouth + 0.25 * age), height + (up - 1.3 * age) * age);
        float radius = lerp(0.05, 0.1, RainRandom(seed + i, 63u));
        float spread = radius * radius + 0.5 * pixel * pixel;
        sum += exp(-dot(miss, miss) / spread) * radius * radius / spread * lerp(0.3, 0.8, near);
    }

    return float4(input.Color.rgb * sum, 0.0);
}

// Deux gouttelettes par impact proche : mouvement balistique, étirées par la pose. Plus fines qu'un pixel, elles sont dessinées sur deux ou
// trois et leur lumière s'étale : d'un pixel de large, elles feraient des poils clairs sur tout le sol.
SplashPixel SpatterVS(uint vertex : SV_VertexID, uint instance : SV_InstanceID)
{
    SplashPixel o = (SplashPixel)0;
    o.Position = float4(0.0, 0.0, -1.0, 1.0);
    uint which = instance % 2u;
    float4 hit = Hits[instance / 2u];
    float life = Module0.x;
    float flight = hit.w * life;
    float distance = length(hit.xyz - CameraPos);
    if (flight >= 0.42 || distance > 10.0 || !CrownShown(hit, false) || OnWater(hit.xyz))
    {
        return o;
    }

    uint seed = HashU(asuint(hit.x) ^ asuint(hit.z)) + which * 31u;
    float angle = RainRandom(seed, 3u) * 6.28318;
    float up = lerp(0.9, 2.1, RainRandom(seed, 4u));
    float out_ = lerp(0.2, 0.75, RainRandom(seed, 5u));
    float3 velocity = float3(cos(angle) * out_, up - Gravity * flight, sin(angle) * out_);
    float3 centre = hit.xyz + float3(cos(angle) * out_ * flight, up * flight - 0.5 * Gravity * flight * flight, sin(angle) * out_ * flight);
    if (centre.y < hit.y)
    {
        return o;
    }

    float3 along = velocity * Module2.z * 0.8;
    float4 a = mul(float4(centre - along, 1.0), ViewProjNoJitter);
    float4 b = mul(float4(centre + along, 1.0), ViewProjNoJitter);
    float2 pixels = (b.xy / b.w - a.xy / a.w) * 0.5 * Resolution;
    float span = max(length(pixels), 0.001);
    float2 direction = pixels / span;
    float2 side = float2(-direction.y, direction.x);
    float truePixels = 0.0016 * PixelsPerMeter(distance);
    const float margin = 2.0;
    float2 corner = RainQuad[vertex];
    float4 clip = corner.y < 0.0 ? a : b;
    clip.xy += (side * corner.x + direction * corner.y) * margin * 2.0 * InvResolution * clip.w;
    o.Position = clip;
    o.Local = corner * float2(margin, 0.5 * span + margin);
    o.Shape = float4(0.5 * span, 0.0, 0.0, 0.0);
    float fade = (1.0 - smoothstep(5.0, 10.0, distance)) * saturate(truePixels / 1.7);
    o.Color = float4(SplashLight(centre, clip) * 0.35 * fade * Module0.y, 0.0);
    return o;
}

float4 SpatterPS(SplashPixel input) : SV_Target
{
    float2 miss = float2(input.Local.x, max(abs(input.Local.y) - input.Shape.x, 0.0));
    return input.Color * exp(-dot(miss, miss) * 1.1);
}
