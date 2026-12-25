// Benchmark MAUS, ville : la pluie sur les murs et les objets (gouttes, filets, coulures, traces sous les baies). Inclus par
// ville_materials.hlsli.
#ifndef MAUS_VILLE_WET_HLSLI
#define MAUS_VILLE_WET_HLSLI

// À 1, une matière se passe de tout ce qu'une flaque efface : relief, gouttes, filets, fentes, coulures fines. Posé par la passe de l'image
// dans le sol, qui a autant de pixels que l'écran, et sous un rayon. Les teintes et les grandes taches ne changent pas.
#ifdef MAUS_RAYS
static float WallLite = 1.0;
#else
static float WallLite = 0.0;
#endif

// Le tirage d'un immeuble va jusqu'à un million : ajouté à une coordonnée, il ne lui laissait que quelques bits, et les taches du mur se
// découpaient en marches. Ce sel, de 0 à 64, décale autant et garde la précision.
float MatSalt(float seed)
{
    return Hash31(float3(seed, 17.0, 29.0)) * 64.0;
}

// Côté de la texture du béton, en texels (log2) : VilleMaterialBank.
#ifdef MAUS_LIGHT
static const float MatConcreteBits = 9.0;
#else
static const float MatConcreteBits = 10.0;
#endif

// Un bruit doux, lu à un seul niveau de détail, entre le grand et le petit côté du pixel : sur un mur vu en rasant, une lecture anisotrope
// coûtait jusqu'à seize fois plus pour la même image, et un mur en fait une vingtaine. g : pas des coordonnées d'un pixel à l'autre.
float4 MatSmooth(float2 uv, float4 g)
{
    float2 d = max(float2(dot(g.xy, g.xy), dot(g.zw, g.zw)), 1e-14);
    return MatConcreteMap.SampleLevel(AnisoWrap, uv, MatConcreteBits + 0.35 * log2(max(d.x, d.y)) + 0.15 * log2(min(d.x, d.y)));
}

// Rayon de la pièce ronde que l'on peint (m), posé par KitMaterial ; 0 pour une pièce plane.
static float MatRound = 0.0;

// Repère d'une pièce. Autour d'un poteau ou d'un tuyau debout, il se déroule avec lui : MatMakeFrame change d'axe à chaque quart de tour, et
// la rouille s'arrêtait net sur quatre lignes droites. La seule couture qui reste est du côté des façades.
MatFrame MatObjectFrame(float3 world, float3 n, out float4 grad)
{
    MatFrame f = MatMakeFrame(world, n);
    grad = MatGrad(f.P);
#ifndef MAUS_RAYS
    float4 turn = float4(ddx(n.xz), ddy(n.xz));
    float2 rise = float2(ddx(world.y), ddy(world.y));
    [branch]
    if (MatRound > 0.0 && abs(n.y) < 0.6)
    {
        float side = world.x > 0.0 ? -1.0 : 1.0;
        float2 c = float2(n.x * side, n.z);
        float2 spin = float2(c.x * turn.y - c.y * turn.x * side, c.x * turn.w - c.y * turn.z * side) * MatRound / max(dot(c, c), 1e-4);
        f.P = float2(atan2(c.y, c.x) * MatRound, world.y);
        f.Along = normalize(float3(-side * n.z, 0.0, side * n.x));
        grad = float4(spin.x, rise.x, spin.y, rise.y);
    }
#endif
    return f;
}

// Lectures permises dans une branche : les dérivées sont données. grad = MatGrad, en mètres par pixel ; scale : coordonnées de texture par
// mètre, le long du mur et en hauteur.
float4 MatConcreteGrad(float2 uv, float4 grad, float2 scale)
{
    return MatSmooth(uv, grad * scale.xyxy);
}

// La texture du béton répétée tous les `size` mètres (le long du mur, en hauteur) : chaque retour glisse de 0,38 période en hauteur, si bien
// que rien ne se remarque de loin en loin, même très étiré. C'est elle qui dessine coulures, voiles d'eau et taches.
float4 MatSlide(float2 p, float4 grad, float2 size, float shift)
{
    const float slip = 0.381966;
    float2 uv = p / size;
    float4 g = grad / size.xyxy;
    return MatSmooth(float2(uv.x, uv.y + uv.x * slip) + shift, float4(g.x, g.y + g.x * slip, g.z, g.w + g.z * slip));
}

float4 MatCrackGrad(float2 uv, float4 grad, float scale)
{
    float4 g = grad * scale;
    return MatCrackMap.SampleGrad(AnisoWrap, uv, g.xy, g.zw);
}

// Gouttes sur une vitre, une tôle, une caisse : x, y = pente de l'eau ; z = masque. Elles glissent par colonnes et laissent une trace derrière elles.
float3 MatDropLayer(float2 p, float time, float cell, float layer)
{
    if (WallLite > 0.5)
    {
        return 0.0;
    }

    const float stretch = 2.6;
    // Une goutte de quelques pixels attrape une lampe d'un coup et la perd l'image d'après : ses bords s'adoucissent d'un pixel, puis elle
    // s'efface.
    float pixel = max(MatWidth(p.x, 1.0), 1e-5) / cell;
    float seen = saturate((0.14 - pixel) / 0.08);
    float soft = pixel * 0.7;
    float2 q = float2(p.x / cell, p.y / (cell * stretch));
    float column = floor(q.x);
    float3 c = Hash33(float3(column, layer, 41.0));
    q.y += (time * (0.05 + 0.3 * c.x) + c.y * 5.0) / (cell * stretch);
    float2 id = floor(q);
    float2 f = frac(q) - 0.5;
    float3 r = Hash33(float3(id, layer));
    float2 center = float2((r.x - 0.64) * 0.5 + sin(q.y * 4.0 + r.z * TAU) * 0.06, (r.y - 0.5) * 0.5);
    float2 d = (f - center) * float2(1.0, stretch * 0.62);
    // Une case sur quatre environ reste sèche : sa goutte est retirée par le masque, jamais par un rayon nul (smoothstep à bornes égales
    // divise par zéro et peut donner une pente immense, cause probable de points noirs sur les vitres vues en rasant).
    float present = step(0.28, r.x);
    float radius = lerp(0.09, 0.24, r.z);
    float drop = smoothstep(radius + soft, max(radius * 0.55 - soft, 0.0), length(d)) * present;
    float trail = smoothstep(0.06 + soft, 0.012, abs(f.x - center.x)) * smoothstep(center.y, center.y + 0.45, f.y) * smoothstep(0.5, 0.38, f.y) * present * 0.45;
    float2 slope = d / radius * drop;
    slope.x += (f.x - center.x) * trail * 4.0;
    return float3(slope * 0.42, saturate(drop + trail)) * seen;
}

// Filets d'eau sur une face verticale, le long d'une coordonnée a du monde (m) : un par colonne de 5,5 cm, une sur deux environ. Larges de
// trois à huit millimètres, ils cherchent leur chemin, se coupent, et une perle y glisse. Plus fins qu'un pixel, ils deviennent une humidité
// moyenne au lieu de scintiller. Rend la part couverte (x) et la pente de l'eau en travers (y) : ronde, nulle au milieu du filet.
float2 MatRivuletColumns(float a, float y, float salt, float time)
{
    const float cell = 0.055;
    float place = a / cell + salt;
    float id = floor(place);
    float f = frac(place) - 0.5;
    float3 r = Hash33(float3(id, salt, 17.0));
    float path = (r.z - 0.5) * 0.35 + sin(y * (9.0 + 7.0 * r.x) + r.y * 40.0) * 0.12 + sin(y * (31.0 + 17.0 * r.y) + r.x * 40.0) * 0.05 + sin(y * 83.0 + r.z * 40.0) * 0.018;
    float speed = 0.35 + r.y * 0.9;
    float pulse = frac((y + time * speed) / (0.3 + r.x * 0.5) + r.z * 5.0);
    float bead = pulse * pulse;
    bead *= bead;
    bead *= bead;
    float half0 = lerp(0.028, 0.07, r.y) * (1.0 + 0.7 * bead);
    float across = (f - path) / half0;
    float body = saturate(1.0 - across * across);
    float run = ValueNoise(float3(id * 3.7, (y + time * speed * 0.35) * 2.6, salt));
    float active = step(0.4, r.x) * smoothstep(0.4, 0.55, run);
    float seen = saturate(1.6 - MatWidth(place, 1.0 / cell) / 0.07);
    return float2(lerp(0.06, body * active * (0.7 + 0.3 * bead), seen), across * body * active * seen);
}

// Eau fraîche sur une face verticale (mobilier, poteau, caisse, panneau, tôle) : un film brillant partout, des filets qui coulent avec
// leurs perles, un pied plus sombre et plus mouillé jusqu'où la pluie rebondit du sol. Les lectures le long de z et de x se mêlent selon
// la normale : pas de couture sur un poteau rond. porosity : 0 = peinture, plastique, métal ; 1 = béton, rouille épaisse.
void MatFreshWater(inout VilleMaterial m, float3 world, float porosity)
{
    float3 n = m.Normal;
    float wz = n.x * n.x;
    float wx = n.z * n.z;
    float2 riv = float2(0.06, 0.0);
    float edge = 0.6;
    if (WallLite < 0.5)
    {
        riv = (MatRivuletColumns(world.z, world.y, 0.0, Time) * wz + MatRivuletColumns(world.x, world.y, 7.3, Time) * wx) / max(wz + wx, 1e-4);
        edge = lerp(0.35, 0.85, ValueNoise(float3((world.x + world.z) * 2.1, 0.5, 4.0)));
    }

    float3 tangent = float3(-n.z, 0.0, n.x) * rsqrt(max(n.x * n.x + n.z * n.z, 1e-4));
    float foot = smoothstep(edge, edge * 0.2, world.y) * Weather.y;

    // Perles sur ce qui ne boit pas l'eau : de petites lentilles qui accrochent chaque lampe ; plus fines qu'un pixel, elles s'effacent.
    float a = abs(n.x) >= abs(n.z) ? world.z : world.x;
    float3 beads = MatDropLayer(float2(a, world.y), Time * 0.3, 0.02, 4.0);
    float beaded = saturate(1.5 - MatWidth(a, 1.0) / 0.005) * (1.0 - porosity) * Weather.y;

    // Une peinture ou un plastique mouillés paraissent plus sombres et plus francs : le film d'eau garde une part de la lumière diffuse
    // et lave la poussière ; un filet, plus épais, plus encore.
    float3 deep = lerp(Luminance(m.Albedo).xxx, m.Albedo, 1.25) * 0.82;
    m.Albedo = lerp(m.Albedo, max(deep, 0.0), Weather.y * (1.0 - porosity));
    MatDampen(m, Weather.y * 0.85, porosity, lerp(0.17, 0.36, porosity));
    MatDampen(m, Weather.y * riv.x, porosity, 0.07);
    m.Albedo *= lerp(1.0, 0.72, riv.x * Weather.y * (1.0 - porosity));
    // Le pied, sali par l'eau qui rebondit du trottoir chargée de poussière, et trempé.
    m.Albedo *= lerp(1.0, lerp(0.66, 0.52, porosity), foot);
    m.Roughness = lerp(m.Roughness, min(m.Roughness, 0.14), foot * 0.7);
    m.Normal = normalize(m.Normal + tangent * riv.y * 0.9 + (tangent * beads.x + float3(0.0, beads.y, 0.0)) * beaded * 1.6);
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

// Un mur sous la pluie : humide partout, trempé où ça éclabousse et où ça coule, sec et plus clair à l'abri. top : hauteur du mur ; dirt :
// saleté (0-1) ; shelter : 1 juste sous une avancée, 0 sous la pluie ; sheet : nappe d'eau qui descend là (gouttière percée). Une surface
// qui ne boit pas (émail, peinture) garde toute l'eau en film : c'est elle qui renvoie la rue. L'eau n'a pas d'épaisseur sur un mur : elle se
// lit à ce qu'elle assombrit et fait briller, par langues aux bords mangés, jamais par des plis.
void MatRainOnWall(inout VilleMaterial m, MatFrame f, float4 grad, float3 world, float top, float salt, float porosity, float dirt, float shelter, float sheet)
{
    float pixel = sqrt(max(length(grad.xy) * length(grad.zw), 1e-12));
    float large = MatConcreteGrad(f.P / 19.0 + salt * 0.13, grad, 1.0 / 19.0).a;
    float veil = MatSlide(f.P, grad, float2(2.3, 7.3), salt * 0.31).a;
    // Les langues d'eau, plus fines, qui se séparent et se rejoignent ; puis l'eau qui y descend par à-coups.
    float bend = (large - 0.5) * 0.35 + sin(f.P.y * 1.9 + salt) * 0.02;
    float2 q = f.P + float2(bend, 0.0);
    bool lite = WallLite > 0.5;
    float tongue = MatSlide(q, grad, float2(0.83, 5.3), salt * 0.47).a;
    tongue = lite ? tongue : tongue * 0.65 + MatSlide(q, grad, float2(0.31, 3.7), salt * 0.71).a * 0.35;
    float open = 1.0 - shelter;
    // Son bord suit le grain du mur, s'y accroche et s'y déchire : jamais une ligne droite.
    float grain = lite ? 0.5 : MatConcreteGrad(f.P / 0.9 + salt * 0.37, grad, 1.0 / 0.9).a;
    float flow = smoothstep(0.42, 0.74, tongue * 0.5 + veil * 0.5 + (grain - 0.5) * 0.35);
    flow = saturate(flow * open + sheet);
    float wave = 0.5;
    [branch]
    if (!lite && flow > 0.0)
    {
        wave = MatSlide(q + float2(0.0, Time * 0.6), grad, float2(0.33, 1.9), salt * 0.59).a;
    }

    // Pied du mur : la pluie qui rebondit du trottoir le trempe jusqu'à 45 cm à 1,1 m selon l'endroit, bord irrégulier.
    float splash = 0.0;
    [branch]
    if (world.y < 1.3)
    {
        float splashTop = lite ? 0.78 : lerp(0.45, 1.1, MatSlide(float2(f.P.x, 0.0), grad * float4(1.0, 0.0, 1.0, 0.0), 2.7, salt * 0.21).a);
        splash = smoothstep(splashTop, splashTop * 0.15, world.y + (tongue - 0.5) * 0.3) * (0.7 + 0.3 * large);
    }

    // La trace que l'eau a laissée en descendant du haut du mur : plus sombre, plus ou moins longue selon l'endroit, jamais plus sale que le mur.
    float fromTop = top - 0.1 - f.P.y;
    [branch]
    if (fromTop > 0.0 && fromTop < 6.0)
    {
        float reach = lite ? 3.2 : lerp(0.8, 6.0, smoothstep(0.35, 0.7, MatSlide(float2(f.P.x, 0.0), grad * float4(1.0, 0.0, 1.0, 0.0), 1.3, salt * 0.83).a));
        float trace = saturate(1.0 - fromTop / reach) * smoothstep(0.38, 0.62, tongue);
        m.Albedo *= lerp(1.0, 0.5, saturate(trace * (0.45 + 0.55 * large) * (0.45 + dirt)));
    }

    m.Albedo *= lerp(1.0, float3(0.6, 0.58, 0.55), splash * 0.85);
    m.Albedo *= lerp(1.0, 1.18, shelter);

    // L'eau descend par larges voiles ; entre eux, le mur n'est qu'humide.
    float soaked = smoothstep(0.42, 0.72, veil * 0.75 + large * 0.35);
    float damp = saturate((0.32 + 0.5 * soaked) * open + splash);
    float slick = 1.0 - porosity;
    MatDampen(m, Weather.y * damp, porosity, lerp(lerp(0.36, 0.24, soaked), 0.2, splash));
    MatDampen(m, Weather.y * open * slick * (0.55 + 0.45 * soaked), porosity, lerp(0.13, 0.22, porosity));
    // Une brique ou un enduit restent rugueux sous leur film d'eau : ils traînent les lumières au lieu de les refléter par éclats.
    MatDampen(m, Weather.y * flow * 0.9, porosity, lerp(lerp(0.1, 0.19, wave), 0.29, smoothstep(0.45, 0.95, porosity)));
    m.Wet = max(m.Wet, Weather.y * (flow * 0.7 + splash * 0.3 + open * slick * 0.35));

    // De près, sur l'émail et la peinture, de vrais filets.
    [branch]
    if (!lite && slick * open > 0.3 && pixel < 0.005)
    {
        float2 riv = MatRivuletColumns(f.P.x, f.P.y, salt, Time);
        float keep = slick * open * smoothstep(0.35, 0.6, veil * 0.6 + tongue * 0.4) * Weather.y;
        m.Normal = normalize(m.Normal + f.Along * riv.y * 0.6 * keep);
        m.Roughness = lerp(m.Roughness, 0.07, riv.x * keep);
        m.Albedo *= lerp(1.0, 0.75, riv.x * keep);
    }
}

// La pluie selon l'orientation : ce qui regarde vers le haut retient l'eau, ce qui regarde vers le bas reste presque sec, un mur ruisselle.
void MatRainOnFace(inout VilleMaterial m, MatFrame f, float4 grad, float3 world, float top, float salt, float porosity, float dirt, float shelter, float sheet)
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
        MatRainOnWall(m, f, grad, world, top, salt, porosity, dirt, shelter, sheet);
    }
}

// ---------------------------------------------------------------------------------------------------------------
// Les coulures sous les baies.
// ---------------------------------------------------------------------------------------------------------------

// Grille des baies d'une façade, telle que VilleBuildings la donne à ses pièces (même codage que la façade peinte de ville_buildings.hlsl) :
// trim = pas, hauteur d'étage, travées × 10 + rez-de-chaussée ; extra.x = origine le long du mur (+10 000 si le sens est inverse) ;
// |extra.y| = 100 + largeur × 10 + hauteur / 10 ; ses dernières décimales portent le retrait de la vitre et son montant, que rien ici ne lit.
// Un extra.y négatif donne la grille seule, sans peindre de baies.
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
    // Une coulure ne s'écarte pas de plus de 30 cm de son appui : la moitié d'un mur n'en a aucune à calculer.
    [branch]
    if (inBays <= 0.0 || abs(x) > half0 + 0.3)
    {
        return 0.0;
    }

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
    float mottle = MatConcreteMap.SampleLevel(AnisoWrap, float2(a / 0.7, world.y / 2.3) + MatSalt(seed), 3.0).a;
    float scale = lerp(0.5, 1.3, mottle) * (1.2 + 2.0 * dirt);
    float grime = saturate(MatOpeningGrime(a, world.y, g, seed, top, pixel) * scale);

    float3 grey = Luminance(m.Albedo) * float3(0.9, 0.91, 0.93);
    m.Albedo = lerp(m.Albedo, lerp(m.Albedo, grey, 0.5) * 0.45, grime);
    m.Roughness = lerp(m.Roughness, saturate(m.Roughness + 0.04), grime);
    MatDampen(m, Weather.y * grime * 0.45, 0.8, 0.35);
    m.Wet = max(m.Wet, grime * 0.3 * Weather.y);
}

#endif
