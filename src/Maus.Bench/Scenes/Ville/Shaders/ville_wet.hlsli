// Benchmark MAUS, ville : la pluie sur les murs et les objets (gouttes, filets, coulures, traces sous les baies). Inclus par
// ville_materials.hlsli.
#ifndef MAUS_VILLE_WET_HLSLI
#define MAUS_VILLE_WET_HLSLI

// Gouttes sur une vitre, une tôle, une caisse : x, y = pente de l'eau ; z = masque. Elles glissent par colonnes et laissent une trace derrière elles.
float3 MatDropLayer(float2 p, float time, float cell, float layer)
{
    const float stretch = 2.6;
    float2 q = float2(p.x / cell, p.y / (cell * stretch));
    float column = floor(q.x);
    float3 c = Hash33(float3(column, layer, 41.0));
    q.y += (time * (0.05 + 0.3 * c.x) + c.y * 5.0) / (cell * stretch);
    float2 id = floor(q);
    float2 f = frac(q) - 0.5;
    float3 r = Hash33(float3(id, layer));
    float2 center = float2((r.x - 0.5) * 0.5 + sin(q.y * 4.0 + r.z * TAU) * 0.06, (r.y - 0.5) * 0.5);
    float2 d = (f - center) * float2(1.0, stretch * 0.62);
    // Une case sur quatre environ reste sèche : sa goutte est retirée par le masque, jamais par un rayon nul (smoothstep à bornes égales
    // divise par zéro et peut donner une pente immense, cause probable de points noirs sur les vitres vues en rasant).
    float present = step(0.28, r.x);
    float radius = lerp(0.09, 0.24, r.z);
    float drop = smoothstep(radius, radius * 0.55, length(d)) * present;
    float trail = smoothstep(0.06, 0.012, abs(f.x - center.x)) * smoothstep(center.y, center.y + 0.45, f.y) * present * 0.45;
    float2 slope = d / radius * drop;
    slope.x += (f.x - center.x) * trail * 4.0;
    return float3(slope * 0.42, saturate(drop + trail));
}

// Filets d'eau sur une face verticale, le long d'une coordonnée a du monde (m) : colonnes de 7 cm qui serpentent, une sur deux
// environ, coupées par endroits, chacune avec une perle qui glisse. Plus fins qu'un pixel, ils deviennent une humidité moyenne au lieu
// de scintiller. Rend la part couverte (x) et la pente en travers du filet (y).
float2 MatRivuletColumns(float a, float y, float salt, float time)
{
    float meander = sin(y * 2.3 + a * 1.7) * 0.01 + sin(y * 7.1 + a * 3.3) * 0.003;
    float place = (a + meander) / 0.07 + salt;
    float id = floor(place);
    float f = frac(place) - 0.5;
    float3 r = Hash33(float3(id, salt, 17.0));
    float half0 = lerp(0.07, 0.2, r.y);
    float across = f - (r.z - 0.5) * (0.9 - 2.0 * half0);
    float profile = smoothstep(half0, 0.0, abs(across));
    float speed = 0.35 + r.y * 0.9;
    float run = ValueNoise(float3(id * 3.7, (y + time * speed * 0.35) * 1.6, salt));
    float active = step(0.45, r.x) * smoothstep(0.35, 0.55, run);
    float pulse = frac((y + time * speed) / (0.3 + r.x * 0.5) + r.z * 5.0);
    float bead = pulse * pulse;
    bead *= bead;
    bead *= bead;
    float seen = saturate(1.5 - MatWidth(place, 1.0 / 0.07) * 2.5);
    float cover = profile * active * (0.6 + 0.4 * bead);
    float tilt = (across >= 0.0 ? 1.0 : -1.0) * profile * (1.0 - profile) * 4.0 * active;
    return float2(lerp(0.12, cover, seen), tilt * seen);
}

// Eau fraîche sur une face verticale (mobilier, poteau, caisse, panneau, tôle) : un film brillant partout, des filets qui coulent avec
// leurs perles, un pied plus sombre et plus mouillé jusqu'où la pluie rebondit du sol. Les lectures le long de z et de x se mêlent selon
// la normale : pas de couture sur un poteau rond. porosity : 0 = peinture, plastique, métal ; 1 = béton, rouille épaisse.
void MatFreshWater(inout VilleMaterial m, float3 world, float porosity)
{
    float3 n = m.Normal;
    float wz = n.x * n.x;
    float wx = n.z * n.z;
    float2 riv = (MatRivuletColumns(world.z, world.y, 0.0, Time) * wz + MatRivuletColumns(world.x, world.y, 7.3, Time) * wx) / max(wz + wx, 1e-4);
    float3 tangent = float3(-n.z, 0.0, n.x) * rsqrt(max(n.x * n.x + n.z * n.z, 1e-4));
    float edge = lerp(0.35, 0.85, ValueNoise(float3((world.x + world.z) * 2.1, 0.5, 4.0)));
    float foot = smoothstep(edge, edge * 0.2, world.y) * Weather.y;

    // Perles sur ce qui ne boit pas l'eau : de petites lentilles qui accrochent chaque lampe ; plus fines qu'un pixel, elles s'effacent.
    float a = abs(n.x) >= abs(n.z) ? world.z : world.x;
    float3 beads = MatDropLayer(float2(a, world.y), Time * 0.3, 0.02, 4.0);
    float beaded = saturate(1.5 - MatWidth(a, 1.0) / 0.005) * (1.0 - porosity) * Weather.y;

    // Une peinture ou un plastique mouillés paraissent plus sombres et plus francs : le film d'eau garde une part de la lumière diffuse
    // et lave la poussière ; un filet, plus épais, plus encore.
    float3 deep = lerp(Luminance(m.Albedo).xxx, m.Albedo, 1.25) * 0.82;
    m.Albedo = lerp(m.Albedo, max(deep, 0.0), Weather.y * (1.0 - porosity));
    MatDampen(m, Weather.y * 0.85, porosity, lerp(0.2, 0.34, porosity));
    MatDampen(m, Weather.y * riv.x, porosity, 0.07);
    m.Albedo *= lerp(1.0, 0.72, riv.x * Weather.y * (1.0 - porosity));
    // Le pied, sali par l'eau qui rebondit du trottoir chargée de poussière, et trempé.
    m.Albedo *= lerp(1.0, lerp(0.66, 0.52, porosity), foot);
    m.Roughness = lerp(m.Roughness, min(m.Roughness, 0.14), foot * 0.7);
    m.Normal = normalize(m.Normal + tangent * riv.y * 0.25 + (tangent * beads.x + float3(0.0, beads.y, 0.0)) * beaded * 1.6);
    m.Roughness = lerp(m.Roughness, 0.05, beads.z * beaded);
    // Une perle renvoie surtout le ciel et la rue sombres : un point plus sombre, avec son éclat.
    m.Albedo *= lerp(1.0, 0.7, beads.z * beaded);
    m.Wet = max(m.Wet, Weather.y * (lerp(0.4, 0.3, porosity) + 0.4 * riv.x) + 0.2 * foot);
}

// Tout ce qui regarde vers le haut retient l'eau : à appeler sur n'importe quel objet (rebords, mobilier, toits, enseignes). Une face
// verticale reçoit l'eau fraîche qui ruisselle (MatFreshWater).
void MatRainOnTop(inout VilleMaterial m, float3 world, float porosity)
{
    if (abs(m.Normal.y) < 0.35)
    {
        MatFreshWater(m, world, porosity);
        return;
    }

    float up = saturate((m.Normal.y - 0.25) / 0.6);
    float side = 0.22 + 0.2 * saturate(1.0 - world.y / 2.5);
    MatDampen(m, Weather.y * lerp(side, 1.0, up), porosity, lerp(0.42, 0.2, up));

    // Sur le dessus, une fine couche d'eau qui stagne, par endroits.
    if (up > 0.5)
    {
        float patches = MatConcreteMap.SampleLevel(AnisoWrap, world.xz / 1.7, 2.0).a;
        m.Wet = max(m.Wet, up * Weather.y * smoothstep(0.35, 0.75, patches) * 0.8);
    }
}

// Bandes d'eau qui coulent le long d'un mur : trois tailles de colonnes qui serpentent, avec des renflements qui descendent.
struct MatRunoff
{
    float Film;     // eau qui coule (0-1)
    float Stain;    // trace laissée par des années de coulures (0-1)
    float Tilt;     // pente du filet, en travers
};

MatRunoff MatWallRunoff(float along, float up, float top, float seed, float time)
{
    MatRunoff o;
    o.Film = 0.0;
    o.Stain = 0.0;
    o.Tilt = 0.0;
    float meander = sin(up * 0.83 + along * 0.31) * 0.018 + sin(up * 3.1 + along * 1.7) * 0.004;
#ifdef MAUS_LIGHT
    const int layers = 2;
#else
    const int layers = 3;
#endif
    for (int layer = 0; layer < layers; layer++)
    {
        float width = layer == 0 ? 0.61 : (layer == 1 ? 0.27 : 0.113);
        float place = (along + meander * (1.0 + layer)) / width + layer * 7.3 + seed * 0.37;
        float id = floor(place);
        float f = frac(place) - 0.5;
        float3 r = Hash33(float3(id, seed, layer));
        float half0 = lerp(0.09, 0.3, r.y);
        float center = (r.z - 0.5) * (0.9 - 2.0 * half0);
        float across = f - center;
        float profile = smoothstep(half0, 0.0, abs(across));
        profile *= profile;

        // Chaque filet naît à sa propre hauteur.
        float start = top * lerp(0.2, 1.0, frac(r.z * 7.3));
        float below = smoothstep(start + 0.05, start - 0.6, up);
        float active = step(lerp(0.62, 0.8, layer * 0.5), r.x) * below;

        float speed = 0.7 + r.y * 0.9;
        float spacing = 0.7 + r.x * 0.9;
        float pulse = frac((up + time * speed) / spacing + r.y * 5.0);
        float bead = pulse * pulse * pulse * pulse * pulse * pulse;

        o.Film += profile * active * (0.55 + 0.3 * bead) * (layer == 0 ? 0.6 : 0.8);
        // La trace ancienne part du haut du mur (corniche, couronnement) et s'éteint plus ou moins bas : jamais deux fois la même.
        float fromTop = top - lerp(0.05, 0.9, frac(r.x * 5.3)) - up;
        float reach = lerp(0.6, 4.5, frac(r.y * 3.7));
        float trace = step(0.0, fromTop) * saturate(1.0 - fromTop / reach);
        o.Stain += profile * trace * sqrt(trace) * step(0.45, r.x) * (layer == 0 ? 0.55 : 0.35);
        o.Tilt += active * profile * (1.0 - profile) * 4.0 * (across >= 0.0 ? 1.0 : -1.0);
    }

    o.Film = saturate(o.Film);
    o.Stain = saturate(o.Stain);
    return o;
}

// Un mur sous la pluie : humide partout, plus bas où ça éclabousse, abîmé par les coulures anciennes, parcouru par les bandes d'eau.
// top : hauteur du mur ; dirt : saleté (0-1). Reprend le grand bruit pour que rien ne soit uniforme.
void MatRainOnWall(inout VilleMaterial m, MatFrame f, float3 world, float top, float seed, float porosity, float dirt)
{
    float time = Time;
    float large = MatConcreteAt(f.P / 19.0 + seed * 0.13, 1.0 / 19.0).a;
    // Pied du mur : la pluie qui rebondit du trottoir le trempe jusqu'à 45 cm à 1,1 m selon l'endroit, bord irrégulier.
    float splashTop = lerp(0.45, 1.1, MatConcreteAt(float2(f.P.x / 2.7, 0.3) + seed * 0.21, 1.0 / 2.7).a);
    float splash = smoothstep(splashTop, splashTop * 0.15, world.y) * (0.7 + 0.3 * large);
    float damp = saturate(0.45 + 0.4 * large * large + splash);

    MatRunoff run = MatWallRunoff(f.P.x, world.y, top, seed, time);

    // La trace : plus sombre, et jamais plus sale qu'elle ne l'est vraiment.
    float grime = saturate(run.Stain * (0.45 + 0.55 * large) * (0.35 + dirt));
    m.Albedo *= lerp(1.0, 0.56, grime);
    m.Albedo *= lerp(1.0, float3(0.6, 0.58, 0.55), splash * 0.85);

    // Coulures fraîches : l'eau qui court assombrit encore ce qu'elle mouille et brille, lisse, dans la lumière des enseignes.
    MatDampen(m, Weather.y * damp, porosity, lerp(0.34, 0.22, splash));
    MatDampen(m, Weather.y * run.Film * 0.65, porosity, 0.14);
    m.Normal = normalize(m.Normal + f.Along * run.Tilt * 0.35);
    m.Wet = max(m.Wet, Weather.y * (run.Film * 0.65 + splash * 0.25));
}

// La pluie selon l'orientation : ce qui regarde vers le haut retient l'eau, ce qui regarde vers le bas reste presque sec, un mur ruisselle.
void MatRainOnFace(inout VilleMaterial m, MatFrame f, float3 world, float top, float seed, float porosity, float dirt)
{
    if (f.N.y > 0.5)
    {
        MatRainOnTop(m, world, porosity);
    }
    else if (f.N.y < -0.5)
    {
        MatDampen(m, Weather.y * 0.15, porosity, 0.6);
    }
    else
    {
        MatRainOnWall(m, f, world, top, seed, porosity, dirt);
    }
}

// ---------------------------------------------------------------------------------------------------------------
// Les coulures sous les baies.
// ---------------------------------------------------------------------------------------------------------------

// Grille des baies d'une façade, telle que VilleBuildings la donne à ses pièces (même codage que la façade peinte de ville_buildings.hlsl) :
// trim = pas, hauteur d'étage, travées × 10 + rez-de-chaussée ; extra.x = origine le long du mur (+10 000 si le sens est inverse) ;
// |extra.y| = 100 + largeur × 10 + hauteur / 10. Un extra.y négatif donne la grille seule, sans peindre de baies.
struct MatOpenings
{
    float Pitch;
    float FloorHeight;
    float Ground;
    float Bays;
    float Origin;
    float Direction;
    float Width;
    float Height;
    float Sill;
};

// Faux si la pièce ne porte pas de grille.
bool MatReadOpenings(float3 trim, float2 extra, out MatOpenings g)
{
    float code = abs(extra.y) - 100.0;
    float wi = floor(code + 0.001);
    g.Pitch = abs(trim.r);
    g.FloorHeight = trim.g;
    g.Bays = floor(trim.b / 10.0 + 0.001);
    g.Ground = trim.b - g.Bays * 10.0;
    g.Width = wi / 10.0;
    g.Height = round((code - wi) * 100.0) / 10.0;
    g.Origin = extra.x > 5000.0 ? extra.x - 10000.0 : extra.x;
    g.Direction = extra.x > 5000.0 ? -1.0 : 1.0;
    g.Sill = max(0.25, (g.FloorHeight - g.Height) * 0.6);
    return code > 0.5 && g.Pitch > 0.5 && g.FloorHeight > 1.5 && g.Width > 0.05;
}

// Une coulure : part de x0 sous l'appui, serpente, s'élargit en descendant et s'éteint avec un bout irrégulier. pixel : taille d'un pixel
// le long du mur ; une coulure plus fine qu'un pixel garde son poids au lieu de scintiller.
float MatDrip(float x, float below, float x0, float width, float reach, float seed, float pixel)
{
    float wobble = sin(below * 5.3 + seed * 37.0) * 0.012 * below + sin(below * 17.0 + seed * 11.0) * 0.004;
    float w = width * (1.0 + below * 0.45);
    float seen = max(w, pixel);
    float profile = smoothstep(seen, seen * 0.25, abs(x - x0 - wobble)) * (w / seen);
    float tip = reach * (0.85 + 0.15 * sin(seed * 91.0 + x * 40.0));
    float fade = saturate(1.0 - below / max(tip, 0.01)) * step(0.0, below);
    return profile * fade * sqrt(fade);
}

// Coulures de saleté sous chaque appui de fenêtre : aux deux coins surtout, quelques filets au milieu, un voile juste sous l'appui ;
// longueur, force et nombre tirés par fenêtre, donc jamais deux fois pareilles. Grisâtres, plus sombres, mouillées quand il pleut :
// l'eau suit les mêmes chemins. top : haut de la façade ; dirt : saleté de l'immeuble (0-1).
float MatOpeningGrime(float a, float y, MatOpenings g, float seed, float top, float pixel)
{
    float s = (a - g.Origin) * g.Direction / g.Pitch;
    float j = floor(s);
    float x = (s - j - 0.5) * g.Pitch;
    float inBays = g.Bays > 0.0 ? step(0.0, j) * step(j, g.Bays - 1.0) : 1.0;
    float half0 = g.Width * 0.5 + 0.035;

    float grime = 0.0;
    float k0 = ceil((y - g.Ground - g.Sill) / g.FloorHeight);
    [unroll]
    for (int i = 0; i < 2; i++)
    {
        float k = k0 + i;
        float sill = g.Ground + k * g.FloorHeight + g.Sill;
        float below = sill - y;
        float exists = step(0.0, k) * step(sill + g.Height, top - 0.6);
        float3 h = Hash33(float3(seed, k * 17.0 + 3.0, j * 29.0 + 5.0));
        float3 h2 = Hash33(float3(seed + 7.0, k * 13.0 + 1.0, j * 31.0 + 9.0));
        float strength = lerp(0.12, 1.0, h.x * h.x);
        float reach = g.FloorHeight * lerp(0.2, 1.6, h.y * h.y);

        float d = MatDrip(x, below, -half0 + (h2.x - 0.5) * 0.05, lerp(0.018, 0.05, h2.y), reach * lerp(0.5, 1.2, h2.z), h.z, pixel) * step(0.2, h2.z);
        d += MatDrip(x, below, half0 + (h2.y - 0.5) * 0.05, lerp(0.018, 0.05, h2.z), reach * lerp(0.5, 1.2, h2.x), h.y, pixel) * step(0.25, h2.x);
        [unroll]
        for (int q = 0; q < 3; q++)
        {
            float3 r = Hash33(float3(seed + q * 3.1, k * 7.0 + q, j * 5.0 + 2.0));
            d += MatDrip(x, below, (r.x - 0.5) * g.Width * 0.9, lerp(0.008, 0.028, r.y), reach * lerp(0.15, 0.85, r.z), r.x + q, pixel) * step(0.4, r.z) * lerp(0.35, 0.9, r.y);
        }

        // Voile sous l'appui, sur sa largeur : plus ou moins haut.
        float wash = smoothstep(half0 + 0.03, half0 - 0.06, abs(x)) * exp(-max(below, 0.0) / lerp(0.05, 0.3, h2.x)) * step(0.0, below) * lerp(0.25, 0.7, h.z);
        grime += (d + wash) * strength * exists;
    }

    return grime * inBays;
}

void MatOpeningStreaks(inout VilleMaterial m, float3 world, float3 n, MatOpenings g, float seed, float top, float dirt)
{
    bool facesX = abs(n.x) >= abs(n.z);
    float a = facesX ? world.z : world.x;
    float pixel = max(MatWidth(a, 1.0), 1e-4);
    float mottle = MatConcreteMap.SampleLevel(AnisoWrap, float2(a / 0.7, world.y / 2.3) + seed * 0.07, 3.0).a;
    float scale = lerp(0.5, 1.3, mottle) * (1.2 + 2.0 * dirt);
    float raw = MatOpeningGrime(a, world.y, g, seed, top, pixel);
    float grime = saturate(raw * scale);

#ifndef MAUS_LIGHT
    // Épaisseur : une coulure ancienne est un dépôt de suie et de calcaire, à peine en relief (1 mm au plus), qui accroche la lumière
    // rasante sur son bord. Pente lue sur 3 mm ou un pixel.
    [branch]
    if (raw > 0.001 && pixel < 0.01)
    {
        float e = max(pixel, 0.003);
        float ga = saturate(MatOpeningGrime(a + e, world.y, g, seed, top, pixel) * scale) - grime;
        float gy = saturate(MatOpeningGrime(a, world.y + e, g, seed, top, pixel) * scale) - grime;
        float3 along = facesX ? float3(0.0, 0.0, 1.0) : float3(1.0, 0.0, 0.0);
        along = normalize(along - n * dot(along, n));
        float fade = saturate(2.0 - pixel / 0.005);
        m.Normal = normalize(m.Normal - (along * ga + float3(0.0, gy, 0.0)) / e * 0.001 * fade);
    }
#endif

    float3 grey = Luminance(m.Albedo) * float3(0.9, 0.91, 0.93);
    m.Albedo = lerp(m.Albedo, lerp(m.Albedo, grey, 0.5) * 0.45, grime);
    m.Roughness = lerp(m.Roughness, saturate(m.Roughness + 0.04), grime);
    MatDampen(m, Weather.y * grime * 0.45, 0.8, 0.35);
    m.Wet = max(m.Wet, grime * 0.3 * Weather.y);
}

#endif
