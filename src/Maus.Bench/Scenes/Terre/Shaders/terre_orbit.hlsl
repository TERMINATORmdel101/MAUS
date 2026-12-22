// Benchmark MAUS, la Terre vue de l'orbite basse : un rayon par échantillon, de la caméra (400 km) à travers l'air, les nuages,
// jusqu'au sol ou à l'espace. Tout est calculé ici, pixel par pixel : diffusion de Rayleigh et de Mie, absorption par l'ozone,
// ombre de la Terre dans l'air, nuages en volume éclairés par le soleil (avec leur ombre propre et leur ombre au sol), reflet du
// soleil sur la mer (Cox et Munk), relief, lumières des villes, lueur verte de l'air, étoiles, soleil aplati et rougi par la
// réfraction au ras de l'horizon, éclairs dans les nuages.
#include "terre_common.hlsli"

// Carte du vent : le tampon du processeur (demi-flottants) devient une texture filtrée.
float4 TerreFlowPS(FullscreenOut input) : SV_Target
{
    uint2 cell = uint2(input.Position.xy);
    uint2 packed = FlowCells[cell.y * (uint)Grid.x + cell.x];
    return float4(f16tof32(packed.x), f16tof32(packed.x >> 16), f16tof32(packed.y), f16tof32(packed.y >> 16));
}

// Nuages en un point : couverture de l'image de la NASA lue là où le vent l'a poussée, plus les enclumes des orages ; le sommet
// monte avec la couverture (cumulus bas, tours d'orage hautes), le détail calculé ronge les bords et sculpte le dessus.
// footprint : taille du pixel au point (km) ; chaque lecture prend le niveau de détail qui lui revient (pas de crénelage).
// coarse : sans le détail fin (lectures d'ombre lointaines, où il ne se voit pas).
float CloudDensity(float3 p, float footprint, bool coarse)
{
    float h = length(p) - Planet.x;
    float2 uv = LatLonUV(p);
    float4 flow = Weather.x > 0.5 ? Flow.SampleLevel(LinearWrap, uv, 0) : 0.0;
    float2 cuv = uv + flow.xy;
    float cover = saturate((Clouds.SampleLevel(LinearWrap, cuv, log2(max(footprint * 2048.0 / Circumference, 1.0))) - 0.06) * 1.25);
    cover = max(cover, flow.z);
    if (cover < 0.02)
    {
        return 0.0;
    }

    // Le détail fin est lu un niveau plus flou que le pixel : bords doux, sans grain au pixel près.
    float4 big = Detail.SampleLevel(LinearWrap, cuv * float2(64.0, 32.0), log2(max(footprint / 0.61, 1.0)));
    float4 cell = Detail.SampleLevel(LinearWrap, cuv * float2(128.0, 64.0) + big.xy * 0.03, log2(max(footprint / 0.3, 1.0)) + 1.5);
    float4 fine = coarse ? 0.5 : Detail.SampleLevel(LinearWrap, cuv * float2(512.0, 256.0) + big.xy * 0.02, log2(max(footprint / 0.076, 1.0)) + 1.0);

    // Sommet : bosses d'environ 5 km (cumulus), arrondies par des cellules lues floues pour ne pas dessiner d'écailles, plus
    // hautes avec la couverture ; tours d'orage (flow.w) en bourgeons.
    float dome = saturate(0.7 * cell.b + 0.45 * sqrt(cell.a) - 0.1);
    float top = Planet.z + 0.4 + (8.5 * cover * cover) * (0.45 + 0.9 * big.r) * (0.55 + 0.6 * dome) + 3.2 * cover * dome * (0.6 + 0.8 * fine.r)
        + flow.w * 0.7 * (0.7 + 0.45 * dome + 0.2 * fine.r);
    float hn = saturate((h - Planet.z) / max(top - Planet.z, 0.2));
    float profile = smoothstep(0.0, 0.06, hn) * (1.0 - smoothstep(0.78, 1.0, hn));

    // Érosion qui change avec la hauteur (deux canaux mêlés) : le nuage n'est plus un simple extrudé de la carte.
    float erode = 0.4 * big.g + 0.35 * lerp(fine.b, fine.g, hn) + 0.25 * fine.a;
    float body = cover * 1.7 - (1.0 - erode) * 0.5 - hn * hn * 0.35;
    return smoothstep(0.0, 0.35, body) * saturate(body * 1.6 + 0.2) * profile;
}

// Lumière du ciel qui tombe sur une surface (approximation) : bleu du ciel selon la hauteur du soleil, qui reste bleu profond
// sous l'horizon (heure bleue), et une frange orangée puis jaune seulement autour du lever ou du coucher.
float3 SkyAmbient(float3 up, float3 sun)
{
    float mu = dot(up, sun);
    float3 blue = lerp(float3(0.0025, 0.006, 0.02), float3(0.009, 0.016, 0.03), smoothstep(0.0, 0.3, mu)) * smoothstep(-0.2, 0.3, mu);
    float3 dawn = lerp(float3(0.008, 0.0035, 0.0008), float3(0.008, 0.0062, 0.0025), smoothstep(-0.02, 0.1, mu));
    return Ozone.w * (blue + dawn * smoothstep(-0.07, 0.0, mu) * (1.0 - smoothstep(0.02, 0.22, mu)));
}

// Clair de lune qui arrive sur un lieu de verticale up : seulement la nuit (de jour il est noyé dans le soleil, et rien n'est
// calculé pour lui), et si la lune est au-dessus de l'horizon du lieu. Même bascule jour/nuit que les lumières des villes.
float3 MoonLight(float3 up, float3 sun)
{
    float night = saturate(0.5 - dot(up, sun) * 9.0);
    return Moon.w * MoonTint * night * smoothstep(-0.02, 0.12, dot(up, Moon.xyz));
}

// Reflet d'un astre sur la mer (pentes des vagues de Cox et Munk, variance s2) : part renvoyée vers l'œil, avant plafond.
float SeaGlint(float3 light, float3 rd, float3 up, float s2, float cosView)
{
    float3 h = normalize(light - rd);
    float cb = max(dot(h, up), 1e-3);
    float tan2 = (1.0 - cb * cb) / (cb * cb);
    float slopes = exp(-tan2 / s2) / (PI * s2);
    float fresnel = 0.02 + 0.98 * pow(1.0 - saturate(dot(h, light)), 5.0);
    return fresnel * slopes / (4.0 * cosView * cb * cb * cb * cb);
}

// Lumière des villes la nuit (unités HDR), orangée pour les lampes au sodium, plus blanche au cœur des grandes villes.
float3 CityLight(float2 uv, float lod, float night, float footprint)
{
    float li = Lights.SampleLevel(LinearWrap, uv, lod);
    li = li * li * (0.4 + 0.6 * li);
    float4 d = Detail.SampleLevel(LinearWrap, uv * float2(2048.0, 1024.0), max(log2(footprint / 0.6), 0.0));
    li *= lerp(1.0, 0.25 + 1.6 * d.a * d.b, saturate(1.5 - footprint * 0.5));
    float3 color = lerp(float3(1.0, 0.5, 0.18), float3(1.0, 0.8, 0.56), saturate(li * 2.0));
    return Glow.x * li * color * night;
}

// Ombre des nuages au sol : quatre lectures le long du rayon du soleil, de 1,6 à 8 km d'altitude, chacune pesée par l'épaisseur
// de sa tranche et l'obliquité du soleil ; détail au kilomètre, pour que l'ombre ait la forme du nuage.
float CloudShadow(float3 p, float3 up, float3 sun, float footprint)
{
    float slope = max(dot(up, sun), 0.08);
    float depth = 0.0;
    float fp = max(footprint, 0.6);
    [unroll]
    for (int k = 0; k < 4; k++)
    {
        float altitude = Planet.z + 0.4 + k * (k + 3.0) * 0.35;
        float slice = 1.2 + k * 1.0;
        depth += CloudDensity(p + sun * (altitude / slope), fp * (1.0 + k * 0.4), k > 0) * slice;
    }

    return exp(-March.w * depth * 0.8 / slope);
}

// Sol : surface de juillet, relief en lumière rasante, mer qui renvoie le soleil, villes la nuit.
float3 Ground(float3 p, float3 rd, float t, float3 sun)
{
    float3 up = normalize(p);
    float cosView = max(dot(up, -rd), 0.02);
    float footprint = t * Weather.z / sqrt(cosView);
    float2 uv = LatLonUV(p);
    float2 size;
    Surface.GetDimensions(size.x, size.y);
    float lod = log2(max(footprint * size.x / Circumference, 1.0));
    float3 albedo = Surface.SampleLevel(LinearWrap, uv, lod).rgb;

    float2 rsize;
    Relief.GetDimensions(rsize.x, rsize.y);
    float rlod = log2(max(footprint * rsize.x / Circumference, 1.0));

    // Côte : le relief est lissé sur un texel avant d'être comparé au seuil de la mer, et la mer se fond dans la terre sur une
    // bande étroite ; sinon la côte dessine les marches de la texture (elles se voyaient surtout au bord du reflet du soleil).
    float2 texel = exp2(max(rlod, 0.0)) / rsize;
    float rel = 0.25 * (Relief.SampleLevel(LinearWrap, uv + texel * float2(0.5, 0.5), rlod) + Relief.SampleLevel(LinearWrap, uv + texel * float2(-0.5, 0.5), rlod)
        + Relief.SampleLevel(LinearWrap, uv + texel * float2(0.5, -0.5), rlod) + Relief.SampleLevel(LinearWrap, uv - texel * float2(0.5, 0.5), rlod));
    float seaMix = saturate((Grid.w - rel) * 22.0 + 0.5);
    bool sea = seaMix > 0.0;
    bool land = seaMix < 1.0;

    float3 north = normalize(float3(0.0, 1.0, 0.0) - up * up.y);
    float3 east = cross(north, up);
    float3 normal = up;
    if (land)
    {
        // Pente lue sur le relief, à l'échelle du niveau de détail lu ; altitude exagérée (Grid.z).
        float2 e = exp2(max(rlod, 0.0)) / rsize;
        float hE = Relief.SampleLevel(LinearWrap, uv + float2(e.x, 0.0), rlod);
        float hW = Relief.SampleLevel(LinearWrap, uv - float2(e.x, 0.0), rlod);
        float hN = Relief.SampleLevel(LinearWrap, uv - float2(0.0, e.y), rlod);
        float hS = Relief.SampleLevel(LinearWrap, uv + float2(0.0, e.y), rlod);
        float km = Grid.z * 255.0 / 183.0;
        float cosLat = max(sqrt(1.0 - up.y * up.y), 0.05);
        float dE = (hE - hW) * km / (2.0 * e.x * Circumference * cosLat);
        float dN = (hN - hS) * km / (e.y * Circumference);
        normal = normalize(up - dE * east - dN * north);
    }

    float3 sunLight = Ozone.w * SunTransmittance(p + up * 0.05, sun);
    float shadow = max(sunLight.r, max(sunLight.g, sunLight.b)) > 0.0 ? CloudShadow(p, up, sun, footprint) : 0.0;
    sunLight *= shadow;
    float night = saturate(0.5 - dot(up, sun) * 9.0);
    float3 sky = SkyAmbient(up, sun);
    float3 seaColor = 0.0;
    float3 landColor = 0.0;

    // Clair de lune : ombre des nuages comprise, plus un peu de ciel de nuit pour que les ombres ne soient pas des trous noirs.
    float3 moonLight = MoonLight(up, sun);
    float3 moonSky = moonLight * 0.03;
    if (moonLight.b > 0.0)
    {
        moonLight *= CloudShadow(p, up, Moon.xyz, footprint);
    }

    // Détail calculé qui casse le flou de l'image de près : parcelles, grain, variations lentes, plus fort sur les terres.
    float4 d = Detail.SampleLevel(LinearWrap, uv * float2(1024.0, 512.0), max(log2(footprint / 1.2), 0.0));
    float4 dBig = Detail.SampleLevel(LinearWrap, uv * float2(128.0, 64.0), max(log2(footprint / 9.0), 0.0));
    float near = saturate(2.0 - footprint * 0.6);

    if (sea)
    {
        // Mer : corps sombre, ciel reflété (Fresnel), et reflet du soleil sur les vagues (pentes de Cox et Munk, vent variable).
        float wind = 4.0 + 9.0 * dBig.g + 2.0 * d.r;
        float s2 = 0.003 + 0.00512 * wind;
        float glint = SeaGlint(sun, rd, up, s2, cosView);
        float fresnelView = 0.02 + 0.98 * pow(1.0 - cosView, 5.0);
        float3 body = albedo * (1.0 - fresnelView) * (sunLight * max(dot(up, sun), 0.0) / PI + moonLight * max(dot(up, Moon.xyz), 0.0) / PI + sky + moonSky);

        // Plafond en douceur (plus de plateau à bord net), et soleil rasant : les vagues se font de l'ombre, le reflet s'éteint
        // peu à peu vers le terminateur au lieu d'être coupé d'un trait droit (rectangle jaune au coucher et au lever).
        float cap = 1.0 + 11.0 * smoothstep(0.03, 0.25, cosView);
        float graze = smoothstep(0.0, 0.14, dot(up, sun));
        seaColor = body + sunLight * cap * (1.0 - exp(-glint / cap)) * graze + fresnelView * (sky + moonSky) * 1.2;

        // Reflet de la lune : un chemin de lumière argenté, plus large et plus doux que celui du soleil (plafond en douceur).
        if (moonLight.b > 0.0)
        {
            float moonGlint = SeaGlint(Moon.xyz, rd, up, s2 * 1.6, cosView);
            seaColor += moonLight * 4.0 * (1.0 - exp(-moonGlint * 0.25));
        }
    }

    if (land)
    {
        float grain = lerp(1.0, (0.78 + 0.44 * d.b) * (0.85 + 0.3 * d.a), near) * (0.88 + 0.24 * dBig.r);
        albedo *= grain;

        // Sous la lune, les couleurs des terres s'éteignent (peu de lumière : l'œil et le film ne gardent presque que les valeurs).
        float3 moonAlbedo = 0.7 * lerp(albedo, dot(albedo, float3(0.3, 0.5, 0.2)), 0.6);
        landColor = albedo * (sunLight * max(dot(normal, sun), 0.0) / PI + sky)
            + moonAlbedo * (moonLight * max(dot(normal, Moon.xyz), 0.0) / PI + moonSky);
    }

    float3 color = lerp(landColor, seaColor, seaMix);
    color += CityLight(uv, max(log2(max(footprint * 13500.0 / Circumference, 1.0)), 0.0), night, footprint) * lerp(1.0, 0.4, seaMix);
    return color;
}

// Ciel derrière : étoiles (points d'un pixel, éclat en loi de puissance, couleurs de corps noir approchées).
float3 Stars(float3 d)
{
    float3 a = abs(d);
    float2 uv;
    float face;
    if (a.x >= a.y && a.x >= a.z)
    {
        uv = d.yz / a.x;
        face = d.x > 0.0 ? 0.0 : 1.0;
    }
    else if (a.y >= a.z)
    {
        uv = d.xz / a.y;
        face = d.y > 0.0 ? 2.0 : 3.0;
    }
    else
    {
        uv = d.xy / a.z;
        face = d.z > 0.0 ? 4.0 : 5.0;
    }

    float n = 1.5 / max(Weather.z, 1e-5);
    float2 g = (uv * 0.5 + 0.5) * n;
    float2 cell = floor(g);
    float h = Hash31(float3(cell, face));
    if (h > 0.012)
    {
        return 0.0;
    }

    float2 center = cell + 0.3 + 0.4 * float2(Hash31(float3(cell, face + 11.0)), Hash31(float3(cell, face + 23.0)));
    float r2 = dot(g - center, g - center) * 2.25;
    float brightness = pow(h / 0.012, 7.0) * 40.0 + 0.3;
    float temperature = Hash31(float3(cell, face + 37.0));
    float3 tint = lerp(float3(1.0, 0.75, 0.55), float3(0.75, 0.85, 1.0), temperature);
    return Glow.z * brightness * tint * exp(-r2 * 2.5);
}

// Soleil vu à travers l'air : le rayon rasant est courbé vers la Terre (réfraction, jusqu'à 1,2° au ras du sol, hauteur
// d'échelle 7 km) : le bas du disque est relevé plus que le haut, le soleil s'aplatit en se couchant.
float3 SunDisc(float3 ro, float3 rd, float3 sun)
{
    float tc = -dot(ro, rd);
    float3 dir = rd;
    float ht = 1000.0;
    if (tc > 0.0)
    {
        float3 pc = ro + rd * tc;
        ht = length(pc) - Planet.x;
        dir = normalize(rd - normalize(pc) * 0.0204 * exp(-max(ht, 0.0) / 7.0));
    }

    float s = length(cross(dir, sun)) / SunAngularRadius;
    if (dot(dir, sun) <= 0.0 || s >= 1.0)
    {
        return 0.0;
    }

    // Plafond d'éclat (l'appareil sature de toute façon) : bas au ras de l'horizon, pour que le rouge et l'aplatissement
    // donnés par l'air se lisent et que le halo ne mange pas le bord de la Terre.
    float limb = 1.0 - 0.6 * (1.0 - sqrt(1.0 - s * s));
    // Le rayon courbé descend plus bas que la droite suivie par la marche de l'air : rougissement en plus (traversée entière à
    // cette hauteur, lue dans la table). Le soleil reste plus vif que la bande orangée, mais rouge : le vert ne sature pas.
    float low = smoothstep(22.0, 100.0, ht);
    float3 bent = ht < 80.0 ? AirTransmittance(Planet.x + max(ht, 0.0) * 0.3, 0.0) : 1.0;
    return min(Ozone.w / (PI * SunAngularRadius * SunAngularRadius), 30.0 + 130.0 * low * low) * limb * bent * bent;
}

// Lueur verte de l'air (oxygène, raie à 557,7 nm, couche de 97 ± 5 km), ondulée par les ondes de gravité.
float3 Airglow(float3 ro, float3 rd, bool ground)
{
    float2 outer = RaySphere(ro, rd, Planet.x + 112.0);
    if (outer.y <= 0.0)
    {
        return 0.0;
    }

    float2 inner = RaySphere(ro, rd, Planet.x + 84.0);
    float t0 = max(outer.x, 0.0);
    float t1 = inner.x > 0.0 ? inner.x : outer.y;
    // Couche fine (± 2 km) : 16 pas ; les ondes de gravité sont lues une fois, au milieu de la traversée.
    float dt = (t1 - t0) / 16.0;
    float waves = Detail.SampleLevel(LinearWrap, LatLonUV(ro + rd * (0.5 * (t0 + t1))) * float2(48.0, 24.0) + Weather.w * 0.0005, 0).g;
    float sum = 0.0;
    [loop]
    for (int i = 0; i < 16; i++)
    {
        float h = length(ro + rd * (t0 + (i + 0.5) * dt)) - Planet.x;
        sum += exp(-((h - 97.0) * (h - 97.0)) / 8.0) * dt;
    }

    sum *= 0.5 + waves;

    // Rayon qui ne touche pas la couche du bas : la moitié de derrière, symétrique. Sous la couche (entre le bord de la Terre
    // et 84 km), la traversée est oblique : la lueur y reste discrète, la bande se lit comme un fil au-dessus du bord. Vers le
    // sol, elle se perd dans le noir : atténuée pour ne pas teinter les terres.
    sum *= ground ? 0.2 : (inner.x > 0.0 ? 0.5 : 2.0);
    return Glow.y * sum * float3(0.32, 1.0, 0.42);
}

// Un rayon complet. jitter décale le premier pas (air et nuages) ; le grain qui en reste est moyenné par les rayons du pixel.
float3 Trace(float3 ro, float3 rd, float jitter, float3 sun)
{
    float rg = Planet.x;
    float2 atm = RaySphere(ro, rd, Planet.y);
    float2 gnd = RaySphere(ro, rd, rg);
    bool ground = gnd.x > 0.0;
    float3 glow = Airglow(ro, rd, ground);
    if (atm.y <= 0.0)
    {
        return Stars(rd) + SunDisc(ro, rd, sun) + glow;
    }

    float t0 = max(atm.x, 0.0);
    float t1 = ground ? gnd.x : atm.y;

    // Éclairs proches du rayon seulement (masque) : la boucle des nuages ne regarde qu'eux.
    uint flashMask = 0u;
    int flashes = (int)Weather.y;
    [loop]
    for (int f = 0; f < flashes; f++)
    {
        float4 a = Flashes[f * 2];
        float radius = Flashes[f * 2 + 1].x;
        float3 toFlash = a.xyz - ro;
        float along = dot(toFlash, rd);
        float off = length(toFlash - rd * along);
        if (along > 0.0 && off < radius * 3.0)
        {
            flashMask |= 1u << (uint)f;
        }
    }

    // Nuages : marche dans la couche, du sommet le plus haut à leur base (ou à la sortie de la couche).
    float3 cloudLight = 0.0;
    float cloudT = 1.0;
    float tCloud = t1;
    float2 shell = RaySphere(ro, rd, rg + Planet.w);
    if (shell.y > 0.0 && shell.x < t1)
    {
        float2 base = RaySphere(ro, rd, rg + Planet.z);
        float c0 = max(shell.x, 0.0);
        float c1 = base.x > 0.0 ? base.x : min(shell.y, t1);
        float span = c1 - c0;
        int steps = (int)clamp(ceil(span / 0.55), 10.0, March.y);
        float dt = span / steps;
        float cosSun = dot(rd, sun);
        float phase = lerp(HgPhase(cosSun, 0.7), HgPhase(cosSun, -0.25), 0.3);
        float phase2 = lerp(HgPhase(cosSun, 0.35), HgPhase(cosSun, -0.12), 0.3);
        float cosMoon = dot(rd, Moon.xyz);
        float phaseMoon = lerp(HgPhase(cosMoon, 0.7), HgPhase(cosMoon, -0.25), 0.3);
        float phaseMoon2 = lerp(HgPhase(cosMoon, 0.35), HgPhase(cosMoon, -0.12), 0.3);
        float footprint = c0 * Weather.z;
        float first = -1.0;
        [loop]
        for (int i = 0; i < steps; i++)
        {
            float t = c0 + (i + jitter) * dt;
            float3 p = ro + rd * t;
            float density = CloudDensity(p, t * Weather.z, false);
            if (density > 0.003)
            {
                first = first < 0.0 ? t : first;
                float3 up = normalize(p);
                float sigma = density * March.w;

                // Lumière du soleil dans le nuage : profondeur optique vers le soleil sur quatre lectures (jusqu'à 5,5 km : les
                // tours ombrent leurs voisines et leur propre flanc), diffusion multiple approchée par octaves (Wrenninge 2013),
                // assombrie au cœur (effet « poudre ») ; plus le ciel par le haut et le rebond du sol, faibles à la base.
                float3 sunT = SunTransmittance(p, sun);
                float depth = 0.0;
                if (sunT.r + sunT.g + sunT.b > 0.0)
                {
                    depth += CloudDensity(p + sun * 0.35, footprint, false) * 0.5;
                    depth += CloudDensity(p + sun * 1.2, footprint * 1.5, false) * 1.1;
                    // Soleil rasant : les lectures lointaines restent à la même hauteur et noirciraient tout le dessus ; le
                    // haut des bosses, lui, reçoit la lumière (nuages roses de l'aube).
                    float far = saturate(dot(up, sun) * 4.0 + 0.15);
                    depth += CloudDensity(p + sun * 3.0, footprint * 2.0, true) * 1.8 * far;
                    depth += CloudDensity(p + sun * 5.5, footprint * 3.0, true) * 2.8 * far;
                }

                float od = depth * March.w;
                float powder = 1.0 - 0.6 * exp(-density * 6.0);
                float ms = exp(-od) * phase + 0.25 * exp(-0.25 * od) * phase2 * powder + 0.08 * exp(-0.08 * od) * 0.08 * powder;
                float h = length(p) - rg;
                float hc = saturate((h - Planet.z) / 6.0);
                float3 light = Ozone.w * sunT * ms * 0.62 + SkyAmbient(up, sun) * (0.25 + 0.8 * hc);

                // Clair de lune dans le nuage, la nuit seulement : deux lectures vers la lune (ombre propre douce), même diffusion
                // multiple approchée que pour le soleil, et un peu de ciel de nuit.
                float3 moon = MoonLight(up, sun);
                if (moon.b > 0.0)
                {
                    float moonDepth = CloudDensity(p + Moon.xyz * 0.4, footprint, false) * 0.6 + CloudDensity(p + Moon.xyz * 1.6, footprint * 1.5, true) * 1.6;
                    float moonOd = moonDepth * March.w;
                    // La part diffuse (dernier terme) compte ici : pendant la nuit la caméra tourne et voit aussi les nuages
                    // avec la lune dans le dos, où la seule diffusion vers l'avant les laissait plus sombres que le désert.
                    float moonMs = exp(-moonOd) * phaseMoon + 0.25 * exp(-0.25 * moonOd) * phaseMoon2 * powder + 0.12 * exp(-0.12 * moonOd) * powder;
                    light += moon * (moonMs * 0.62 + 0.03 * (0.25 + 0.8 * hc));
                }

                // Lumières des villes sous le nuage, sa base orangée la nuit.
                float night = saturate(0.5 - dot(up, sun) * 9.0);
                if (night > 0.0)
                {
                    float li = Lights.SampleLevel(LinearWrap, LatLonUV(p), 5.0);
                    light += Glow.x * 2.5 * li * li * float3(1.0, 0.55, 0.22) * night * exp(-(h - Planet.z) * 0.5);
                }

                // Éclairs : la décharge, sous le sommet, éclaire le nuage par l'intérieur ; la lueur s'étale à l'horizontale,
                // plus vive en bas, découpée par un motif propre à chaque éclair (canaux, poches plus denses) : forme
                // irrégulière. L'éclat au carré raccourcit la traîne : un coup bref, puis presque rien.
                uint mask = flashMask;
                float2 fuv = mask != 0u ? LatLonUV(p) : 0.0;
                [loop]
                while (mask != 0u)
                {
                    uint k = firstbitlow(mask);
                    mask &= mask - 1u;
                    float4 a = Flashes[k * 2];
                    float4 b = Flashes[k * 2 + 1];
                    float3 dp = p - a.xyz;
                    float dv = dot(dp, up);
                    float q = (dot(dp, dp) - dv * dv * 0.6) / (b.x * b.x);
                    float4 n = Detail.SampleLevel(LinearWrap, fuv * float2(320.0, 160.0) + b.yy * float2(7.13, 3.71) + k * 0.173, 1.5);
                    float shape = smoothstep(0.3, 0.8, 0.6 * n.g + 0.4 * n.r + 0.25 * (1.0 - q));
                    float core = exp(-q) * shape * 4.0 + exp(-q * 0.3) * 0.12;
                    light += Glow.w * a.w * min(a.w, 1.5) * core * exp(-max(dv, 0.0) * 0.18) * lerp(float3(0.72, 0.78, 1.0), float3(0.92, 0.88, 1.0), b.y);
                }

                float stepT = exp(-sigma * dt);
                cloudLight += cloudT * light * (1.0 - stepT);
                cloudT *= stepT;
                if (cloudT < 0.015)
                {
                    cloudT = 0.0;
                    break;
                }
            }
        }

        tCloud = first > 0.0 ? first : t1;
    }

    // Air : diffusion simple de Rayleigh et de Mie le long du rayon, plus une part de diffusion multiple (lumière du crépuscule
    // dans le haut de l'air après le coucher). Les nuages s'insèrent à leur distance ; derrière eux, l'air est masqué.
    int samples = (int)March.x;
    float dtAir = (t1 - t0) / samples;
    float cosSun = dot(rd, sun);
    float phaseR = RayleighPhase(cosSun);
    float phaseM = MiePhase(cosSun, Mie.w);
    float cosMoonAir = dot(rd, Moon.xyz);
    float phaseMoonR = RayleighPhase(cosMoonAir);
    float phaseMoonM = MiePhase(cosMoonAir, Mie.w);
    float3 betaR = Rayleigh.xyz;
    float3 light = 0.0;
    float3 trans = 1.0;
    bool inserted = false;
    [loop]
    for (int s = 0; s < samples; s++)
    {
        float t = t0 + (s + jitter) * dtAir;
        float3 p = ro + rd * t;
        float r = length(p);
        float h = r - rg;
        float dR = exp(-h / Rayleigh.w);
        float dM = exp(-h / Mie.z);
        float dO = max(0.0, 1.0 - abs(h - 25.0) / 15.0);
        float3 sigmaT = betaR * dR + Mie.y * dM + Ozone.xyz * dO;
        float3 stepT = exp(-sigmaT * dtAir);
        if (!inserted && t >= tCloud)
        {
            light += trans * cloudLight;
            inserted = true;
        }

        float3 sunT = SunTransmittance(p, sun);
        float muS = dot(p, sun) / r;

        // Ombre des nuages dans l'air bas : l'air sous un nuage ne reçoit plus le soleil. Vue d'en haut, la mer doit l'essentiel
        // de son bleu à cet air : sans cela, l'ombre des nuages ne se lirait que dans le reflet du soleil.
        if (h < Planet.z + 9.0 && sunT.g > 0.0)
        {
            float slope = max(muS, 0.08);
            float hs = max(Planet.z + 1.0 - h, 0.3);
            float od = CloudDensity(p + sun * ((hs + 1.0) / slope), 2.0, true) * 3.0;
            sunT *= exp(-March.w * od * 0.8 / slope);
        }
        // Lumière du crépuscule (diffusion multiple approchée) : orangée près du terminateur, bleu profond plus loin dans
        // l'ombre ; sa couleur est portée par la lumière, pas par la diffusion de Rayleigh, sinon rouge sur bleu vire au violet.
        float3 twilight = lerp(float3(0.22, 0.42, 1.0) * 0.07, AirTransmittance(r, saturate(muS + 0.12)), smoothstep(-0.12, 0.02, muS))
            * smoothstep(-0.3, 0.05, muS) * 0.035;
        float3 scatter = Ozone.w * ((betaR * dR * phaseR + Mie.x * dM * phaseM) * sunT + (lerp(dot(betaR, 1.0 / 3.0), betaR, smoothstep(0.0, 0.2, muS)) * dR + Mie.x * dM) * twilight);

        // Clair de lune diffusé par l'air : un voile bleu nuit sur la mer et les terres (sans lui, la mer de nuit est un trou noir).
        scatter += MoonLight(p / r, sun) * (betaR * dR * phaseMoonR + Mie.x * dM * phaseMoonM);
        float behind = t > tCloud ? cloudT : 1.0;
        light += trans * behind * scatter * (1.0 - stepT) / max(sigmaT, 1e-7);
        trans *= stepT;
    }

    if (!inserted)
    {
        light += trans * cloudLight;
    }

    float3 end = ground ? Ground(ro + rd * t1, rd, t1, sun) : Stars(rd) + SunDisc(ro, rd, sun);
    return light + trans * cloudT * end + glow;
}

// Direction du rayon tirée de la seule rotation de la vue. RayDirection passe par InvViewProj, inversée en float avec la caméra à
// 6 760 km du centre et le plan lointain à 40 000 km : la profondeur du point lointain s'y lit comme 1 - 1/40 000 arrondi, l'erreur
// change à chaque image et l'image entière sautait d'un à deux pixels (tremblement). Ici, ni position ni profondeur n'interviennent.
// ViewRayDirection est définie une seule fois, dans common.hlsli, pour toutes les scènes (même calcul qu'ici auparavant).

SceneOut TerrePS(FullscreenOut input)
{
    float2 pixel = input.Position.xy;
    int rays = (int)March.z;
    float dither = Hash31(float3(pixel, FrameIndex));
    float3 sun = normalize(SunDir);
    float3 sum = 0.0;

    // Plusieurs rayons par pixel, en suite à faible écart (R2) : bord de la Terre, soleil et éclairs nets sans scintiller.
    [loop]
    for (int k = 0; k < rays; k++)
    {
        float2 offset = rays > 1 ? frac(0.5 + k * float2(0.7548777, 0.5698403)) - 0.5 : 0.0;
        float3 direction = ViewRayDirection((pixel + offset) * InvResolution);
        sum += Trace(CameraPos, direction, frac(dither + (float)k / rays), sun);
    }

    SceneOut o;
    o.Color = float4(sum / rays, 1.0);
    o.Velocity = 0.0;
    return o;
}
