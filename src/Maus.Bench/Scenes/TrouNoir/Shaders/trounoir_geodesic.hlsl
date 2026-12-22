// Benchmark MAUS, trou noir : lumière courbée par la gravité, pixel par pixel. Chaque rayon remonte une géodésique nulle de
// Schwarzschild dans son plan d'orbite, par l'équation de Binet d²u/dφ² = 3/2 u² − u (u = 1/r, rs = 1), intégrée en Runge-Kutta
// d'ordre 4 à pas adaptés : fins près du trou et dans le disque, où la marche en volume se fait le long de la courbe même. Le rayon
// traverse le disque autant de fois que sa courbe le croise : images secondaires et anneau de photons viennent seuls.
// Pas de lancer de rayons matériel : un shader plein écran. Écrit pour MAUS.
#include "trounoir_disk.hlsli"
#include "trounoir_sky.hlsli"

void Rk4(inout float u, inout float w, float h)
{
    float k1u = w;
    float k1w = 1.5 * u * u - u;
    float u2 = u + 0.5 * h * k1u;
    float w2 = w + 0.5 * h * k1w;
    float k2w = 1.5 * u2 * u2 - u2;
    float u3 = u + 0.5 * h * w2;
    float w3 = w + 0.5 * h * k2w;
    float k3w = 1.5 * u3 * u3 - u3;
    float u4 = u + h * w3;
    float w4 = w + h * k3w;
    float k4w = 1.5 * u4 * u4 - u4;
    u += h / 6.0 * (k1u + 2.0 * w2 + 2.0 * w3 + w4);
    w += h / 6.0 * (k1w + 2.0 * k2w + 2.0 * k3w + k4w);
}

// Direction de la lumière remontée, d'après la place dans le plan (φ, u) et la pente du/dφ.
float3 Tangent(float3 e1, float3 e2, float phi, float u, float w, out float3 position, out float speed)
{
    float s, c;
    sincos(phi, s, c);
    float3 radial = c * e1 + s * e2;
    float r = 1.0 / u;
    position = radial * r;
    float3 t = (c * e2 - s * e1) * r - (w * r * r) * radial;
    speed = length(t);
    return t / speed;
}

// Lumière du disque le long du rayon ; transmittance vers le ciel (0 si le trou le prend), direction finale, et 1 si le trou prend
// le rayon : deux rayons d'un même pixel dont un seul est pris marquent le bord de l'ombre, là où se tient l'anneau de photons.
float3 Trace(float3 origin, float3 direction, float jitter, float pixelAngle, out float toSky, out float3 away, out float captured)
{
    float r0 = length(origin);
    float3 e1 = origin / r0;
    float3 normal = cross(e1, direction);
    float nl = length(normal);
    float3 fallback = normalize(cross(e1, abs(e1.y) < 0.9 ? float3(0.0, 1.0, 0.0) : float3(1.0, 0.0, 0.0)));
    normal = nl > 1e-6 ? normal / max(nl, 1e-6) : fallback;
    float3 e2 = cross(normal, e1);
    float b = max(dot(direction, e2), 1e-6);
    float u = 1.0 / r0;
    float w = -dot(direction, e1) / (r0 * b);
    float phi = 0.0;

    float3 light = 0.0;
    float transmittance = 1.0;
    float travelled = 0.0;
    bool wasInside = false;
    bool escaped = false;
    float uEscape = 1.0 / SimInfo.z;
    int maxSteps = (int)March.z;
    float outer = DiskShape.y * 1.25;

    [loop]
    for (int i = 0; i < maxSteps; i++)
    {
        float3 p;
        float speed;
        float3 dir = Tangent(e1, e2, phi, u, w, p, speed);
        float r = 1.0 / u;
        float H = DiskHalfThickness(r);
        float slab = 3.5 * H;
        float height = abs(p.y);
        bool inside = height < slab && r > 1.25 && r < outer;
        float ds;
        if (inside)
        {
            // Dans le disque : pas d'une fraction de H sur la verticale, borné en rasant ; premier pas tiré au hasard (tramage).
            ds = clamp(March.y * H / max(abs(dir.y), 0.04), 0.5 * March.y * H, 5.0 * March.y * H);
            if (!wasInside)
            {
                ds *= 0.05 + 0.95 * jitter;
            }

            DiskSample(p + dir * (0.5 * ds), dir, ds, max(travelled, 0.5) * pixelAngle, light, transmittance);
        }
        else
        {
            // Pas plus fins près de la sphère des photons (r = 1,5), pour les rayons qui y tournent presque en cercle (|dr/dφ| < r) :
            // ils font l'anneau et les images secondaires. Ceux qui plongent droit dans le trou gardent leur pas.
            ds = March.x * r * lerp(0.5, 1.0, saturate(max(abs(r - 1.5) * 2.5, abs(w) / u - 0.5)));
            if (r < outer && p.y * dir.y < 0.0)
            {
                // En approche du disque : ne jamais le sauter.
                ds = min(ds, max(height - slab, 0.0) / max(abs(dir.y), 1e-3) + 0.05 * H);
            }
        }

        wasInside = inside;
        Rk4(u, w, ds / speed);
        phi += ds / speed;
        travelled += ds;
        // Gaz opaque : au-delà de 97 % de la lumière prise, la suite ne se voit pas et coûte cher (disque proche à t = 60 à 90).
        if (u >= 1.0 || transmittance < 0.03)
        {
            break;
        }

        if (u < uEscape && w < 0.0)
        {
            escaped = true;
            break;
        }
    }

    toSky = 0.0;
    away = e1;
    captured = u >= 1.0 ? 1.0 : 0.0;
    if (escaped)
    {
        float3 p;
        float speed;
        away = Tangent(e1, e2, phi, u, w, p, speed);

        // Déviation qui reste au-delà du rayon d'échappement, en champ faible : (rs / b)(1 − √(1 − b²/r²)), vers le trou.
        float b = rsqrt(u * u + w * w);
        float rest = (1.0 - sqrt(saturate(1.0 - b * b * u * u))) / b;
        away = away * cos(rest) + cross(normal, away) * sin(rest);
        toSky = transmittance;
    }

    return light;
}

SceneOut TrouNoirPS(FullscreenOut input)
{
    float2 pixel = input.Position.xy;
    int rays = (int)March.w;
    float pixelAngle = SimInfo.w;
    // Tramage du premier pas dans le disque : bruit blanc par pixel, réparti à intervalles égaux entre les rayons (strates : quatre
    // rayons couvrent chacun un quart du pas, moins de grain qu'avec le nombre d'or). Le bruit entrelacé, structuré en diagonales,
    // dessinait un fin quadrillage sur le gaz mince et opaque.
    float dither = Hash31(float3(pixel, FrameIndex));
    float3 sum = 0.0;
    float first = 0.0;
    bool mixed = false;

    // Plusieurs rayons par pixel, en suite à faible écart (R2) : l'anneau de photons et les étoiles restent nets sans scintiller.
    // Le ciel est filtré par l'écart de direction finale d'un pixel au voisin (même rayon k), lu par différences fines.
    [loop]
    for (int k = 0; k < rays; k++)
    {
        float2 offset = rays > 1 ? frac(0.5 + k * float2(0.7548777, 0.5698403)) - 0.5 : 0.0;
        float3 direction = RayDirection((pixel + offset) * InvResolution);
        float toSky;
        float3 away;
        float captured;
        float3 light = Trace(CameraPos, direction, frac(dither + (float)k / rays), pixelAngle, toSky, away, captured);
        float3 dx = ddx_fine(away);
        float3 dy = ddy_fine(away);
        float escapes = toSky > 0.0 ? 1.0 : 0.0;
        bool steady = escapes > 0.5 && ddx_fine(escapes) == 0.0 && ddy_fine(escapes) == 0.0;
        if (toSky > 0.0)
        {
            light += toSky * SkyRadiance(away, dx, dy, steady);
        }

        sum += light;
        first = k == 0 ? captured : first;
        mixed = mixed || captured != first;
    }

    // Anticrénelage adaptatif : si le trou ne prend qu'une partie des rayons du pixel (bord de l'ombre, anneau de photons),
    // moitié autant de rayons encore. Leur ciel, très rapetissé à cet endroit, est pris en lueur moyenne.
    int total = rays;
    if (rays > 1 && mixed)
    {
        int extra = max(rays / 2, 1);
        [loop]
        for (int j = rays; j < rays + extra; j++)
        {
            float2 offset = frac(0.5 + j * float2(0.7548777, 0.5698403)) - 0.5;
            float3 direction = RayDirection((pixel + offset) * InvResolution);
            float toSky;
            float3 away;
            float captured;
            float3 light = Trace(CameraPos, direction, frac(dither + j * 0.6180340), pixelAngle, toSky, away, captured);
            if (toSky > 0.0)
            {
                light += toSky * SkyRadiance(away, 0.0, 0.0, false);
            }

            sum += light;
        }

        total += extra;
    }

    SceneOut o;
    o.Color = float4(sum / total, 1.0);
    o.Velocity = 0.0;
    return o;
}
