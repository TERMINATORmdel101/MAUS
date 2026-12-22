// Benchmark MAUS 2.0, « Aube en montagne » : la forêt, incluse par montagne.hlsl après le relief. Code original (GPL-3.0).
// Les arbres sont placés par le processeur (Cpu/MontagneForest.cs), un par un, et rangés par cases de 8 m (pages de 128 m) ; chaque
// rayon traverse les cases qu'il croise au ras du relief (les pages vides ou survolées de haut sont sautées d'un coup) et touche les arbres : un tronc,
// puis une couronne, cône à étages de branches pour les sapins, goutte bosselée posée au sol pour les genévriers, boule à touffes
// en haut du tronc pour les pins, boule ajourée de rameaux pour les bouleaux sans feuilles (tronc clair). Une enveloppe trouée
// puis un cœur plein : silhouettes déchiquetées, étages visibles de près, lumière qui traverse les bouts de branches ; au loin,
// quand les trous deviennent plus petits qu'un pixel, l'enveloppe se remplit (pas de scintillement). Le pied de chaque arbre
// suit le relief affiné tel que la marche le voit (ForestBaseCS, une fois par image). Chaque arbre assombrit le sol sous sa
// couronne (TreeFoot). Au-delà de ForestFar, la carte de couverture (même calcul du processeur) prend le relais dans les matières.
// La traversée ne garde que la distance et le numéro de ce qu'elle touche ; la surface (normale, hauteur dans la couronne) est
// calculée après, une fois (TreeSurfaceAt) : le coût de toute l'image dépend de la forme de ce code (PLAN.md, « Arbres visibles »).

Texture2D<uint> ForestPages : register(t9);
StructuredBuffer<uint> ForestBuckets : register(t10);
StructuredBuffer<uint> ForestRefs : register(t11);
StructuredBuffer<uint4> ForestTrees : register(t12);
Texture2D ForestCover : register(t13);
StructuredBuffer<float> ForestBase : register(t14);

// Mêmes valeurs que MontagneForest (vérifié par MontagneSceneTests).
static const float ForestBucket = 8.0;
static const int ForestPageBuckets = 16;
static const int ForestBucketsPerSide = 4323;

// Table des pages (t9) : rang de la page + 1 dans les seize bits bas (0 : page sans arbre) ; puis, sur quatorze bits, l'altitude
// qu'aucun arbre de la page ne dépasse, par pas de 0,5 m. ForestPageNear : la page ou une de ses huit voisines porte des arbres.
// ForestBlockEmpty : ni la page ni aucune autre de son bloc de 8 × 8 pages (1 024 m) n'en porte. ForestCeiling : altitude
// qu'aucun arbre ne dépasse nulle part. Mêmes valeurs que MontagneForest (vérifié par MontagneSceneTests).
static const uint ForestPageNear = 0x80000000u;
static const uint ForestBlockEmpty = 0x40000000u;
static const uint ForestPageIndex = 0xffffu;
static const int ForestPageTopShift = 16;
static const uint ForestPageTopMask = 0x3fffu;
static const float ForestPageTopStep = 0.5;
static const float ForestCeiling = 5400.0;

// Hauteur au-dessus du relief brut sous laquelle un rayon peut toucher un arbre (arbre le plus haut et détail du relief).
static const float ForestTop = 75.0;
#if defined(MAUS_LIGHT)
static const float ForestFar = 6000.0;
#else
static const float ForestFar = 12000.0;
#endif

// Distance où le sol cesse d'être assombri sous les couronnes.
static const float FootFar = 6000.0;

// Ce qu'un rayon a touché : le numéro de l'arbre dans les bits bas, la partie touchée dans les quatre bits hauts.
static const uint NoTree = 0xffffffffu;
static const uint TreeIndexMask = 0x0fffffffu;
static const uint PartTrunk = 0u;
static const uint PartCrown = 1u;   // enveloppe de la couronne
static const uint PartCore = 2u;    // cœur plein de la couronne

struct Tree
{
    float2 Center;
    float Height;
    float Radius;
    uint Species; // 0 sapin, 1 pin, 2 genévrier, 3 bouleau
    float Tint;
    float Seed;
};

struct TreeSurface
{
    float3 Normal;
    float U;      // hauteur relative dans la couronne (0 en bas, 1 en haut)
    float Inner;  // 1 : le rayon a passé l'enveloppe et touché le cœur de la couronne
    uint Species; // essence ; 4 : écorce sombre d'un tronc, 5 : écorce claire d'un bouleau
    float Tint;
};

bool ForestOn()
{
    return Params0.z > 0.5;
}

Tree LoadTree(uint index)
{
    uint4 v = ForestTrees[index];
    Tree tr;
    tr.Center = asfloat(v.xy);
    tr.Height = (v.w & 511u) * 0.1;
    tr.Radius = ((v.w >> 9) & 127u) * 0.05;
    tr.Species = (v.w >> 16) & 3u;
    tr.Tint = ((v.w >> 18) & 63u) * (1.0 / 63.0);
    tr.Seed = (v.w >> 24) * (1.0 / 255.0);
    return tr;
}

// Couverture, hauteur moyenne (sur 50 m), part des bouleaux, lande d'arbustes ; repliée en miroir comme le relief.
float4 ForestCoverAt(float2 xz, float lod)
{
    return ForestCover.SampleLevel(LinearClamp, MirrorUV(MapUV(xz)), lod);
}

float TreeHash(uint seed, float a, float b)
{
    return HashU(seed ^ HashU(asuint((int)a) * 1597334677u ^ HashU(asuint((int)b) * 3812015801u))) * (1.0 / 4294967296.0);
}

// Côté d'un pixel à un mètre de la caméra.
float ForestPixel()
{
    return 2.0 * InvResolution.y / Proj[1][1];
}

// Un nombre de 0 à 1 propre à chaque arbre (ses proportions).
float TreeVary(uint index)
{
    return ((index * 2654435761u) >> 8) * (1.0 / 16777216.0);
}

// Forme de la couronne d'un arbre, chacun avec ses proportions. Sapin : cône du sommet jusqu'au bas de la couronne (x). Les
// autres : une boule de centre x et de demi-axe vertical y ; pin, en haut d'un tronc nu ; genévrier, goutte large en bas et
// posée au sol ; bouleau, ajourée, tronc visible presque jusqu'en haut.
float2 CrownShape(Tree tr, uint index)
{
    float v = TreeVary(index);
    float2 shape = float2(0.62, 0.36);
    if (tr.Species == 0u)
    {
        shape = float2(0.06 + 0.20 * v, 0.0);
    }
    else if (tr.Species == 1u)
    {
        shape = float2(0.74 - 0.10 * v, 0.26 + 0.10 * v);
    }
    else if (tr.Species == 2u)
    {
        shape = float2(0.38 + 0.08 * v, 0.62 - 0.08 * v);
    }
    return shape * tr.Height;
}

// Hauteur du bas de la couronne au-dessus du pied.
float CrownBottom(Tree tr, float2 shape)
{
    return tr.Species == 0u ? shape.x : max(shape.x - shape.y, 0.04 * tr.Height);
}

// Tronc : son rayon, et la hauteur où il s'arrête, caché dans la couronne.
float TrunkRadius(Tree tr)
{
    return clamp(0.025 * tr.Height, 0.10, 0.5);
}

float TrunkTop(Tree tr, float2 shape)
{
    return tr.Species == 0u ? 0.6 * tr.Height : shape.x + 0.6 * shape.y;
}

// Vrai si l'enveloppe de la couronne porte du feuillage au point q (relatif au pied de l'arbre, y vers le haut). fill : de 0
// (de près : étages et trous) à 1 (au loin : enveloppe pleine, les trous seraient plus petits qu'un pixel).
bool Foliage(float3 q, Tree tr, uint index, float crownBottom, float fill)
{
    float phi = atan2(q.z, q.x) * (1.0 / TAU) + 0.5;
    float y = q.y - crownBottom;
    uint seed = index * 2654435761u;
    // Bouleau sans feuilles : rameaux fins, la lumière passe à travers.
    float value = 0.0;
    float limit = 0.3 + 0.3 * fill;
    if (tr.Species == 0u)
    {
        // Sapin : étages de branches, larges en bas de chaque étage (bouts retombants), ajourés au-dessus ; sept rayons, chacun
        // décalé en hauteur (les étages ne font pas d'anneaux).
        float sector = floor(phi * 7.0);
        float k = y / (1.3 + 0.7 * tr.Seed) + tr.Seed * 7.0 + TreeHash(seed, sector, 17.0) * 0.9;
        value = frac(k);
        limit = 0.4 + 0.45 * TreeHash(seed, floor(k), sector) + fill;
    }
    else if (tr.Species == 1u)
    {
        value = TreeHash(seed, floor(y / 1.6), floor(phi * 6.0));
        limit = 0.6 + 0.5 * fill;
    }
    else if (tr.Species == 2u)
    {
        value = TreeHash(seed, floor(y / 1.1), floor(phi * 5.0));
        limit = 0.64 + 0.5 * fill;
    }
    else
    {
        value = TreeHash(seed ^ asuint((int)floor(q.x * 4.5)) * 2246822519u, floor(q.y * 4.5), floor(q.z * 4.5));
    }
    return value < limit;
}

// Racines triées de a s² + b s + c = 0 (1e9 sans racine).
float2 QuadricRoots(float a, float b, float c)
{
    float disc = b * b - 4.0 * a * c;
    if (abs(a) < 1e-7 || disc < 0.0)
    {
        return float2(1e9, 1e9);
    }
    float q = sqrt(disc);
    float s0 = (-b - q) / (2.0 * a);
    float s1 = (-b + q) / (2.0 * a);
    return float2(min(s0, s1), max(s0, s1));
}

// Couronne d'un arbre, réduite de scale (1 : l'enveloppe ; moins : le cœur) : distances d'entrée et de sortie du rayon parti
// de o (relatif au pied). Cône vertical de sommet en haut de l'arbre pour le sapin, ellipsoïde pour les autres.
float2 CrownRoots(float3 o, float3 d, Tree tr, float2 shape, float scale)
{
    if (tr.Species == 0u)
    {
        float k = tr.Radius / (tr.Height - shape.x) * scale;
        float k2 = k * k;
        float3 a = o - float3(0.0, tr.Height, 0.0);
        return QuadricRoots(d.x * d.x + d.z * d.z - k2 * d.y * d.y, 2.0 * (a.x * d.x + a.z * d.z - k2 * a.y * d.y), a.x * a.x + a.z * a.z - k2 * a.y * a.y);
    }
    float3 radii = float3(tr.Radius, shape.y, tr.Radius) * scale;
    float3 a = (o - float3(0.0, shape.x, 0.0)) / radii;
    float3 b = d / radii;
    return QuadricRoots(dot(b, b), 2.0 * dot(a, b), dot(a, a) - 1.0);
}

// Un rayon contre un arbre : le tronc, puis la couronne (enveloppe trouée à l'entrée, cœur plein sauf pour les bouleaux,
// enveloppe à la sortie). Ne garde que la distance du point touché et ce qui a été touché.
void TreeTest(float3 ro, float3 rd, uint index, inout float bestT, inout uint bestCode)
{
    Tree tr = LoadTree(index);
    // Rejet rapide : distance du rayon au tronc, vue de dessus, puis hauteur au point le plus proche.
    float2 d2 = rd.xz;
    float dd = max(dot(d2, d2), 1e-8);
    float tc = dot(tr.Center - ro.xz, d2) / dd;
    float2 off = ro.xz + d2 * tc - tr.Center;
    float off2 = dot(off, off);
    if (off2 > tr.Radius * tr.Radius)
    {
        return;
    }
    // Repère centré sur l'arbre, pied sur le relief affiné (précision : la caméra est à des kilomètres).
    float3 o = float3(off.x, ro.y + rd.y * tc - ForestBase[index], off.y);
    float margin = tr.Radius * abs(rd.y) * rsqrt(dd) + 0.5;
    if (o.y < -margin - 1.5 || o.y > tr.Height + margin)
    {
        return;
    }
    float2 shape = CrownShape(tr, index);

    // Tronc : un cylindre, enfoncé d'un mètre et demi sous le pied (sur une pente, il ne flotte pas du côté de l'aval).
    float rt = TrunkRadius(tr);
    if (off2 < rt * rt)
    {
        float s = tc - sqrt((rt * rt - off2) / dd);
        float y = o.y + rd.y * (s - tc);
        if (y > -1.5 && y < TrunkTop(tr, shape) && s > 0.0 && s < bestT)
        {
            bestT = s;
            bestCode = index | (PartTrunk << 28);
        }
    }

    [loop]
    for (uint part = 0u; part < 3u; part++)
    {
        if (part == 1u && tr.Species == 3u)
        {
            continue;
        }
        float2 roots = CrownRoots(o, rd, tr, shape, part == 1u ? (tr.Species == 0u ? 0.62 : 0.65) : 1.0);
        float s = part == 2u ? roots.y : roots.x;
        if (s > 1e8)
        {
            break;
        }
        if (tc + s < 0.0 || tc + s >= bestT)
        {
            continue;
        }
        float3 q = o + rd * s;
        float bottom = CrownBottom(tr, shape);
        if (q.y > tr.Height || q.y < bottom)
        {
            continue;
        }
        if (part != 1u)
        {
            if (!Foliage(q, tr, index, bottom, saturate((tc * ForestPixel() - 0.6) / 1.6)))
            {
                continue;
            }
        }
        bestT = tc + s;
        bestCode = index | ((part == 1u ? PartCore : PartCrown) << 28);
        break;
    }
}

// La surface au point touché par la traversée (une fois par pixel) : normale, hauteur dans la couronne, écorce ou essence.
TreeSurface TreeSurfaceAt(float3 ro, float3 rd, float t, uint code)
{
    uint index = code & TreeIndexMask;
    uint part = code >> 28;
    Tree tr = LoadTree(index);
    float3 q = (ro - float3(tr.Center.x, ForestBase[index], tr.Center.y)) + rd * t;
    float2 shape = CrownShape(tr, index);
    TreeSurface s;
    s.Tint = tr.Tint;
    s.Inner = part == PartCore ? 1.0 : 0.0;
    s.Species = tr.Species;
    float3 n;
    if (part == PartTrunk)
    {
        n = float3(q.x, 0.0, q.z) + 1e-5;
        s.U = saturate(q.y / tr.Height) * 0.6;
        s.Species = tr.Species == 3u ? 5u : 4u;
        s.Normal = normalize(n);
    }
    else
    {
        if (tr.Species == 0u)
        {
            float2 radial = normalize(q.xz + 1e-5);
            n = float3(radial.x, tr.Radius / (tr.Height - shape.x) * (part == PartCore ? 0.62 : 1.0), radial.y);
            s.U = saturate((q.y - shape.x) / (tr.Height - shape.x));
        }
        else
        {
            float3 radii = float3(tr.Radius, shape.y, tr.Radius) * (part == PartCore ? 0.65 : 1.0);
            n = (q - float3(0.0, shape.x, 0.0)) / (radii * radii);
            s.U = saturate((q.y - shape.x + radii.y) / (2.0 * radii.y));
        }
        // Touffes d'aiguilles : la normale bouge d'une touffe à l'autre.
        float3 tuft = Hash33(floor(q * 1.7) + index * 0.137) - 0.5;
        s.Normal = normalize(normalize(n) + tuft * 0.7 + float3(0.0, 0.25, 0.0));
    }
    return s;
}

// Page d'une case : son rang + 1 et ses bits (hors de la carte : aucun arbre, bloc vide).
uint ForestPage(int2 cell)
{
    if (any(cell < 0) || any(cell >= ForestBucketsPerSide))
    {
        return ForestBlockEmpty;
    }
    return ForestPages.Load(int3(cell >> 4, 0));
}

// Arbres touchés par le rayon entre t0 et bestT : le plus proche. Le rayon avance de page en page (128 m) : une page sans arbre
// est sautée d'un pas, un bloc sans arbre (1 024 m) aussi, comme une page dont le rayon survole tous les arbres ; dans les autres, il
// avance de case en case (8 m), dans l'ordre, et s'arrête au premier arbre touché. maxBuckets : cases visitées au plus.
void ForestTrace(float3 ro, float3 rd, float t0, int maxBuckets, inout float bestT, inout uint bestCode)
{
    float t1 = bestT;
    float2 d = rd.xz;
    float2 p = ro.xz + Params3.z + d * t0;
    int2 cell = (int2)floor(p / ForestBucket);
    int2 stepCell = int2(d.x >= 0.0 ? 1 : -1, d.y >= 0.0 ? 1 : -1);
    float2 tDelta = ForestBucket / max(abs(d), 1e-7);
    float2 tNext = t0 + abs((float2(cell) + step(0.0, d)) * ForestBucket - p) / max(abs(d), 1e-7);
    float tIn = t0;
    [loop]
    for (int i = 0; i < 200; i++)
    {
        uint page = ForestPage(cell);
        // Sortie de la page (ou du bloc vide) : sur chaque axe, les cases qu'il reste à y franchir.
        int mask = (page & ForestBlockEmpty) != 0u ? 127 : 15;
        int2 left = int2(stepCell.x > 0 ? mask - (cell.x & mask) : (cell.x & mask), stepCell.y > 0 ? mask - (cell.y & mask) : (cell.y & mask));
        float2 tPage = tNext + float2(left) * tDelta;
        float tOut = min(tPage.x, tPage.y);
        // Le rayon, à son point le plus bas dans la page, passe au-dessus de tous ses arbres : rien à y toucher.
        float top = ((page >> ForestPageTopShift) & ForestPageTopMask) * ForestPageTopStep;
        page = ro.y + rd.y * (rd.y < 0.0 ? min(tOut, t1) : tIn) > top ? 0u : page & ForestPageIndex;
        if (page == 0u)
        {
            // L'axe qui sort franchit ce qui lui reste de cases et une de plus, l'autre celles que le rayon croise entre-temps.
            int2 count = clamp((int2)ceil((tOut - tNext) / tDelta), 0, left);
            if (tPage.x <= tPage.y)
            {
                count.x = left.x + 1;
            }
            else
            {
                count.y = left.y + 1;
            }
            cell += stepCell * count;
            tNext += float2(count) * tDelta;
        }
        else
        {
            int home = (cell.x >> 4) + (cell.y >> 4) * 4096;
            [loop]
            while (maxBuckets > 0 && (cell.x >> 4) + (cell.y >> 4) * 4096 == home)
            {
                maxBuckets--;
                uint entry = ForestBuckets[(page - 1u) * 256u + (uint)(cell.y & 15) * 16u + (uint)(cell.x & 15)];
                uint last = (entry >> 8) + (entry & 255u);
                [loop]
                for (uint k = entry >> 8; k < last; k++)
                {
                    TreeTest(ro, rd, ForestRefs[k], bestT, bestCode);
                }
                // Tout arbre touché avant la sortie de la case est le plus proche : les cases sont vues dans l'ordre.
                if (bestT <= min(tNext.x, tNext.y))
                {
                    maxBuckets = 0;
                }
                else if (tNext.x < tNext.y)
                {
                    cell.x += stepCell.x;
                    tNext.x += tDelta.x;
                }
                else
                {
                    cell.y += stepCell.y;
                    tNext.y += tDelta.y;
                }
            }
        }
        if (maxBuckets <= 0 || tOut >= t1 || (rd.y > 0.0 && ro.y + rd.y * tOut > ForestCeiling))
        {
            break;
        }
        tIn = tOut;
    }
}

// Rayon de la couronne d'un arbre à la hauteur y au-dessus de son pied (0 hors de la couronne).
float CrownRadius(Tree tr, float2 shape, float y)
{
    float r = 0.0;
    if (y > CrownBottom(tr, shape) && y < tr.Height)
    {
        if (tr.Species == 0u)
        {
            r = tr.Radius * (tr.Height - y) / (tr.Height - shape.x);
        }
        else
        {
            float v = (y - shape.x) / shape.y;
            r = tr.Radius * sqrt(saturate(1.0 - v * v));
        }
    }
    return r;
}

// Ce que les arbres retirent à la lumière qui arrive au sol au point p, d'après la seule case du point (elle liste les arbres
// dont la couronne la touche) : le pied de chaque arbre est assombri, il ne flotte pas. x : lumière du ciel gardée sous les
// couronnes (1 hors de tout arbre). y : lumière du soleil gardée : le sol est à l'ombre sous la couronne, du côté opposé au
// soleil et sur les flancs, pas du côté du soleil (rasant, il passe sous les branches).
// L'ombre portée au-delà de la couronne n'est pas dessinée. Elle a été essayée de trois façons le 21/12 (marche de case en case
// vers le soleil ; arbres rangés d'avance dans les cases que leur ombre traverse ; cône simple) : chacune coûte environ 5 ms
// par image dès qu'elle est là, quel que soit le travail fait (voir PLAN.md, « Arbres visibles »). Avant, la canopée était un milieu poreux
// d'après la carte de couverture, sans ombre sous un arbre isolé.
float2 TreeFoot(float3 p, float3 sun)
{
    int2 cell = (int2)floor((p.xz + Params3.z) / ForestBucket);
    uint page = ForestPage(cell) & ForestPageIndex;
    float2 lit = 1.0;
    if (page != 0u)
    {
        float2 d = sun.xz * rsqrt(max(dot(sun.xz, sun.xz), 1e-8));
        uint entry = ForestBuckets[(page - 1u) * 256u + (uint)(cell.y & 15) * 16u + (uint)(cell.x & 15)];
        uint last = (entry >> 8) + (entry & 255u);
        [loop]
        for (uint k = entry >> 8; k < last; k++)
        {
            Tree tr = LoadTree(ForestRefs[k]);
            float2 away = (p.xz - tr.Center) / tr.Radius;
            float q = dot(away, away);
            lit.x = min(lit.x, lerp(0.42, 1.0, smoothstep(0.04, 1.0, q)));
            lit.y = min(lit.y, 1.0 - 0.85 * smoothstep(1.0, 0.3, q) * saturate(0.55 - 0.9 * dot(away, d)));
        }
    }
    return lit;
}

// Couleur des aiguilles et des rameaux (lumière linéaire), une teinte par arbre ; écorce des troncs.
float3 TreeAlbedo(TreeSurface h)
{
    float3 albedo = float3(0.030, 0.050, 0.034);      // sapin de l'Himalaya : vert sombre bleuté
    if (h.Species == 1u)
    {
        albedo = float3(0.048, 0.066, 0.042);         // pin bleu : plus clair, glauque
    }
    else if (h.Species == 2u)
    {
        albedo = float3(0.050, 0.058, 0.041);         // genévrier : vert gris
    }
    else if (h.Species == 3u)
    {
        albedo = float3(0.095, 0.068, 0.062);         // bouleau sans feuilles : rameaux brun pourpre
    }
    // Teinte propre à chaque arbre : du vert bleuté sombre au vert jaune plus clair (âge, santé, exposition).
    float3 tint = lerp(float3(0.78, 0.88, 1.12), float3(1.2, 1.1, 0.8), h.Tint);
    albedo *= tint * (0.7 + 0.6 * h.Tint) * lerp(1.0, 0.6, h.Inner);
    if (h.Species == 4u)
    {
        albedo = float3(0.060, 0.046, 0.036) * (0.8 + 0.4 * h.Tint);   // écorce
    }
    else if (h.Species == 5u)
    {
        albedo = float3(0.36, 0.33, 0.29) * (0.8 + 0.4 * h.Tint);      // écorce claire du bouleau
    }
    return albedo;
}
