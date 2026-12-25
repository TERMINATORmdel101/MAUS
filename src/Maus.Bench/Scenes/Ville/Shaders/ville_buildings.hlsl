// Benchmark MAUS, ville : immeubles (module VilleBuildings). Pièces du Kit, matières par KitMaterial. Derrière chaque vitre, une pièce
// tracée par le shader (murs, sol, plafond, meubles, rideaux, vue en parallaxe) ; derrière chaque vitrine, une boutique. Au loin, la façade
// est une boîte peinte qui reprend les mêmes fenêtres allumées : rien ne change d'aspect quand l'immeuble change de niveau de détail.
#include "ville_kit.hlsli"
#include "ville_rooms.hlsli"
#include "ville_diner.hlsli"

// Rayon de produits, comme dans une supérette : planches tous les 40 cm, et sur chacune des rangées de produits identiques côte à côte
// (trois à huit fois le même), puis un autre produit. Cinq formes : bouteille (épaule, bouchon), boîte (carton droit, bandeau), canette,
// sachet (haut froissé, brillant) et pot de nouilles (évasé, opercule). Ombre au-dessus des produits, réglette des prix au bord de la
// planche. across : mètres le long du rayon ; rise : hauteur au-dessus du sol. Au loin, tout se fond dans sa moyenne au lieu de scintiller.
float3 ShelfAlbedo(float across, float rise, float seed)
{
    float band = floor((rise - 0.12) / 0.4);
    float v = frac((rise - 0.12) / 0.4);
    float h = v * 0.4;

    // Une famille de produits occupe une longueur de 25 à 60 cm ; la case la découpe en exemplaires identiques.
    float run = floor(across / 0.42 + Hash31(float3(band, seed, 3.0)));
    float3 fam = Hash33(float3(run, band * 7.0 + 1.0, seed));
    float3 fam2 = Hash33(float3(run, band * 7.0 + 5.0, seed + 11.0));
    float shape = floor(fam.y * 4.999);
    float width = shape == 0.0 ? lerp(0.065, 0.085, fam.z) : (shape == 1.0 ? lerp(0.07, 0.15, fam.z) : (shape == 2.0 ? 0.066 : (shape == 3.0 ? lerp(0.13, 0.2, fam.z) : 0.1)));
    float height = shape == 0.0 ? lerp(0.2, 0.3, fam2.x) : (shape == 1.0 ? lerp(0.1, 0.28, fam2.x) : (shape == 2.0 ? 0.12 : (shape == 3.0 ? lerp(0.18, 0.26, fam2.x) : 0.11)));
    float u = frac(across / width);
    float fine = saturate(1.0 - fwidth(across) / width * 1.2);
    float fineV = saturate(1.0 - fwidth(h) / 0.02);

    // Emballage : une couleur franche ou du blanc, une couleur de bandeau, rabattues comme sous des tubes fluorescents.
    float3 hue = 0.5 + 0.5 * cos(TAU * (fam.x + float3(0.0, 0.33, 0.67)));
    hue = lerp(Luminance(hue).xxx, hue, lerp(0.45, 0.85, fam2.y)) * lerp(0.35, 0.9, fam2.z);
    hue = fam2.y < 0.22 ? float3(0.85, 0.84, 0.8) : hue;
    float3 accent = 0.5 + 0.5 * cos(TAU * (frac(fam.x + 0.4 + fam2.z * 0.3) + float3(0.0, 0.33, 0.67)));

    // Silhouette : la largeur du produit selon la hauteur.
    float y = h - 0.045;
    float t = saturate(y / height);
    float hw = 0.42;
    if (shape == 0.0)
    {
        hw = t < 0.62 ? 0.36 : (t < 0.82 ? lerp(0.36, 0.13, (t - 0.62) / 0.2) : 0.13);
    }
    else if (shape == 2.0)
    {
        hw = 0.4;
    }
    else if (shape == 3.0)
    {
        hw = 0.46 - 0.05 * smoothstep(0.85, 1.0, t) * (0.5 + 0.5 * sin(u * 40.0));
    }
    else if (shape == 4.0)
    {
        hw = lerp(0.34, 0.44, t);
    }

    float inside = step(0.0, y) * step(y, height) * step(abs(u - 0.5), hw);
    inside = lerp(saturate(height / 0.35) * 0.8, inside, fine * fineV);

    // Modelé : cylindre pour bouteilles, canettes et pots ; plat pour boîtes et sachets, avec un reflet des tubes.
    float x = (u - 0.5) / max(hw, 0.05);
    float shade = shape == 1.0 ? 0.92 + 0.08 * step(abs(x), 0.85) : 0.55 + 0.45 * sqrt(saturate(1.0 - x * x));
    float glint = shape == 1.0 ? 0.0 : exp(-pow((x + 0.45) / 0.12, 2.0)) * (shape == 3.0 ? 0.5 : 0.35);
    float3 color = hue;
    float stripe = smoothstep(0.02, 0.0, abs(t - lerp(0.35, 0.6, fam.z)) - lerp(0.05, 0.14, fam2.x));
    color = lerp(color, accent * 0.85, stripe * step(0.3, fam2.z));
    float panel = step(abs(x), 0.6) * step(abs(t - 0.5), 0.18) * step(fam.z, 0.6);
    color = lerp(color, float3(0.88, 0.86, 0.8), panel * 0.6);
    if (shape == 0.0)
    {
        color = t > 0.88 ? accent * 0.7 : (t > 0.62 ? lerp(hue, float3(0.75, 0.8, 0.82), 0.5) : color);
    }
    else if (shape == 2.0)
    {
        color = t > 0.92 ? float3(0.6, 0.6, 0.62) : color;
    }
    else if (shape == 4.0)
    {
        color = t > 0.93 ? float3(0.85, 0.84, 0.8) : color;
    }

    float3 product = (color * shade + glint) * lerp(0.75, 1.0, t);

    // Fond du rayon : tôle claire dans l'ombre de la planche du dessus, plus sombre entre les produits.
    float3 back = lerp(float3(0.05, 0.05, 0.055), float3(0.25, 0.25, 0.24), smoothstep(0.85, 0.35, v)) * lerp(0.6, 1.0, fine);
    float3 albedo = lerp(back, product, saturate(inside));

    // Planche et réglette des prix : liseré clair, étiquettes blanches ou jaunes sous chaque famille.
    float rail = 1.0 - smoothstep(0.035, 0.045, h);
    float tagU = frac(across / 0.42 + Hash31(float3(band, seed, 3.0)));
    float tag = step(0.05, tagU) * step(tagU, 0.22) * step(0.008, h) * step(h, 0.032);
    float3 strip = lerp(float3(0.55, 0.56, 0.56), fam2.x < 0.25 ? float3(0.95, 0.85, 0.2) : float3(0.95, 0.94, 0.9), tag * fine);
    return lerp(albedo, strip, rail);
}

// Une boutique derrière sa vitrine. kind : 0 claire, 1 restaurant, 2 froide, 3 chaude et feutrée ; p.Trim.rgb = sa lumière.
float3 ShopRadiance(KitPixel p, float2 size, float kind)
{
    float3 tone = p.Trim.rgb;
    float3 h = Hash33(float3(p.Seed, 91.0, kind));
    float3 n = normalize(p.Normal);
    float3 along = normalize(cross(KitUp, n));
    float3 view = normalize(p.World - CameraPos);
    float3 dir = float3(dot(view, along), dot(view, KitUp), max(-dot(view, n), 0.03));
    float2 local = (p.UV - 0.5) * size;
    float halfWidth = size.x * 0.5 + 0.05;
    float floorY = -size.y * 0.5 - 0.28;
    float ceilY = floorY + 3.0;
    float depth = 6.0 + 3.0 * h.x;
    float3 o = float3(local, 0.0);
    float2 trace = RoomTrace(o, dir, halfWidth, floorY, ceilY, depth);
    float3 hit = o + dir * trace.x;
    bool bright = kind == 0.0 || kind == 2.0;

    // Taille du pixel sur la vitre, et ce qu'elle gagne par mètre de profondeur : prises ici, hors de toute branche.
    float2 blur = float2(length(fwidth(local)), length(fwidth(dir.xy / dir.z))) * 0.7;
    [branch]
    if (kind == 1.0)
    {
        return DinerRadiance(o, dir, trace, halfWidth, floorY, ceilY, depth, tone, h, p.Seed, blur);
    }

    float3 albedo = bright ? float3(0.5, 0.5, 0.48) : float3(0.07, 0.05, 0.04);
    float3 emit = 0.0;
    float rise = hit.y - floorY;
    float across = trace.y == 0.0 ? hit.z : hit.x;
    if (trace.y == 1.0)
    {
        if (dir.y < 0.0)
        {
            // Sol : carrelage clair et brillant dans les boutiques claires, parquet sombre ailleurs.
            float2 cell = floor(hit.xz / (bright ? 0.6 : 0.15));
            albedo = (bright ? float3(0.36, 0.36, 0.35) : float3(0.12, 0.07, 0.04)) * lerp(0.82, 1.12, Hash31(float3(cell, 4.0)));
        }
        else
        {
            // Plafond : rangées de tubes, ou suspensions chaudes.
            albedo = bright ? float3(0.45, 0.45, 0.44) : float3(0.1, 0.08, 0.06);
            if (bright)
            {
                float rows = abs(frac(hit.z / 1.8 + h.y) - 0.5) * 1.8;
                emit = tone * 2.6 * RectMask(float2(rows, hit.x), float2(-0.08, -halfWidth + 0.5), float2(0.08, halfWidth - 0.5));
            }
            else
            {
                float2 spot = (frac(hit.xz / float2(1.6, 1.8) + h.yz) - 0.5) * float2(1.6, 1.8);
                emit = tone * 4.0 * exp(-dot(spot, spot) / 0.006);
            }
        }
    }
    else if (rise > 0.12 && rise < 2.05)
    {
        if (bright)
        {
            albedo = ShelfAlbedo(across, rise, p.Seed + trace.y);
        }
        else
        {
            // Bar : bouteilles éclairées par-derrière sur le mur du fond.
            float3 bottles = ShelfAlbedo(across * 1.6, rise, p.Seed + 3.0);
            albedo = float3(0.05, 0.035, 0.03);
            emit = trace.y == 2.0 && rise > 0.9 ? tone * 0.5 * bottles * bottles : 0.0;
        }
    }
    else if (bright && rise >= 2.05)
    {
        // Au-dessus des rayons : le bandeau de couleur du magasin, puis un mur jauni que les tubes n'éclairent pas partout pareil.
        float3 hue = 0.5 + 0.5 * cos(TAU * (h.z + float3(0.0, 0.33, 0.67)));
        float band = DinerEdge(0.14 - abs(rise - 2.24), blur.x + blur.y * hit.z);
        float stripe = DinerEdge(0.02 - abs(rise - 2.17), blur.x + blur.y * hit.z);
        albedo = float3(0.4, 0.39, 0.35) * lerp(0.6, 1.0, ValueNoise(float3(across * 0.9, rise * 1.3, p.Seed)));
        albedo = lerp(albedo, lerp(Luminance(hue).xxx, hue, 0.6) * 0.42, band);
        albedo = lerp(albedo, 0.55.xxx, stripe);
    }

    // Gondole ou comptoir : un plan entre la vitrine et le fond, pour la profondeur.
    float zs = depth * (0.3 + 0.15 * h.y);
    float ts = zs / dir.z;
    float2 slab = o.xy + dir.xy * ts;
    float x0 = -halfWidth + 0.4 + h.z * max(halfWidth - 1.6, 0.0);
    float slabHeight = bright ? 1.45 : 1.05;
    float near = ts < trace.x ? RectMask(slab, float2(x0, floorY), float2(x0 + 2.4, floorY + slabHeight)) : 0.0;
    float3 slabAlbedo = bright ? ShelfAlbedo(slab.x, slab.y - floorY, p.Seed + 9.0) : float3(0.12, 0.08, 0.05);
    albedo = lerp(albedo, slabAlbedo, near);
    emit *= 1.0 - near;
    hit = lerp(hit, float3(slab, zs), near);

    // Lumière : plus forte en haut et près de la vitrine ; les boutiques feutrées ont des flaques de lumière sous leurs suspensions.
    float height01 = saturate((hit.y - floorY) / 3.0);
    float light = bright ? lerp(0.55, 1.0, height01) * lerp(1.0, 0.7, saturate(hit.z / depth)) : lerp(0.3, 0.8, height01 * height01) + 0.6 * near;
    // Exposée un cran sous la vitrine : seuls les tubes du plafond saturent, les rayons gardent leur détail.
    float3 c = albedo * tone * 0.42 * light + emit;

    // Affichettes scotchées sur la vitre d'un magasin, en bas ou sous l'imposte : la lumière du dedans passe à travers le papier.
    [branch]
    if (bright)
    {
        float slot = local.x / 0.92 + h.x * 5.0;
        float3 g = Hash33(float3(floor(slot), p.Seed, 41.0));
        float2 reach = lerp(float2(0.13, 0.18), float2(0.21, 0.29), g.y);
        float2 q = float2((frac(slot) - 0.5) * 0.92 + (g.z - 0.5) * 0.3, local.y - (g.y > 0.4 ? -size.y * 0.5 + 0.42 + 0.2 * g.z : 0.3 + 0.12 * g.z));
        q = float2(q.x + q.y * (g.z - 0.5) * 0.05, q.y - q.x * (g.z - 0.5) * 0.05);
        float rim = min(reach.x - abs(q.x), reach.y - abs(q.y));
        float sheet = DinerEdge(rim, max(blur.x, 1e-3)) * step(g.x, 0.42);
        float3 print = lerp(WallPrint(q / reach * 0.5 + 0.5, g.zxy, reach * 2.0, blur.x), 0.6, DinerEdge(0.016 - rim, blur.x));
        c = lerp(c, print * tone * 0.3, sheet);
    }

    return c;
}

// En deçà de cette distance (m), de vraies baies remplacent la façade peinte (VilleBuildings.MidDistance, × 0,7 en mode léger).
#ifdef MAUS_LIGHT
static const float PaintedFrom = 115.5;
#else
static const float PaintedFrom = 165.0;
#endif

// Part de RoomAverage que montre une vraie pièce (RoomRadiance) vue de biais, puis de face : sans rideau, rideaux, voilage, store.
static const float2 PaintedRoom[4] = { float2(0.25, 0.41), float2(0.46, 0.47), float2(0.6, 0.8), float2(0.44, 0.59) };

// Part de RoomAverage qui sort d'une vraie baie (VilleBuildingParts.Window, MatGlass) vue sous le même angle. De biais, le tableau et le cadre
// cachent un bord de la vitre, le montant du milieu (post) un bout de la moitié suivante, et la vitre laisse passer bien moins de lumière.
// view : vers l'œil ; size : largeur et hauteur de la baie (m) ; recess : retrait de la vitre derrière le mur (m).
float3 PaintedBay(float4 state, float3 view, float3 n, float2 size, float recess, float post)
{
    float facing = clamp(dot(view, n), 0.02, 1.0);
    float2 slant = abs(float2(abs(n.x) >= abs(n.z) ? view.z : view.x, view.y)) / facing;
    float2 shade = max(recess * slant, 0.055 + 0.03 * slant);
    float before = max(size.x * 0.5 - 0.03 * post - shade.x, 0.0);
    float after = max(size.x - 0.055 - max(size.x * 0.5 + (0.03 + 0.05 * slant.x) * post, shade.x), 0.0);
    float glass = (before + after) * max(size.y - 0.055 - shade.y, 0.0) / (size.x * size.y);
    float2 room = state.x == 1.0 ? PaintedRoom[(uint)state.z] : (state.x == 2.0 ? float2(0.17, 0.31) : float2(0.42, 0.5));
    return float3(0.86, 0.9, 0.88) * (0.96 * (1.0 - pow(1.0 - facing, 5.0)) * lerp(room.x, room.y, facing) * glass);
}

// Façade peinte (de loin, flancs, fond de ville) : baies d'après Trim.rgb (pas, étage, rez-de-chaussée et travées), Extra (origine, tailles).
// De près, de vraies baies prennent la place de celles d'un immeuble : à cet instant, les deux donnent la même lumière (VilleMursTests).
void PaintFacade(inout VilleMaterial m, KitPixel p)
{
    if (p.Extra.y < 100.0 || abs(p.Normal.y) > 0.5)
    {
        return;
    }

    // Pas négatif : flanc sans vitrines au rez-de-chaussée.
    float pitch = abs(p.Trim.r);
    float floorHeight = p.Trim.g;
    float bays = floor(p.Trim.b / 10.0 + 0.001);
    float ground = p.Trim.b - bays * 10.0;
    float code = p.Extra.y - 100.0;
    float wi = floor(code + 0.001);
    float w = wi / 10.0;
    float h = round((code - wi) * 100.0) / 10.0;
    float origin = p.Extra.x;
    float direction = 1.0;
    if (origin > 5000.0)
    {
        origin -= 10000.0;
        direction = -1.0;
    }

    float3 n = normalize(p.Normal);
    float a = abs(n.x) >= abs(n.z) ? p.World.z : p.World.x;
    float s = (a - origin) * direction / pitch;
    float j = floor(s);
    float xl = (s - j - 0.5) * pitch;
    float y = p.World.y - ground;
    float k = floor(y / floorHeight);
    float yl = y - k * floorHeight;
    float sill = max(0.25, (floorHeight - h) * 0.6);
    float top = p.Color.a;
    float valid = step(0.0, k) * step(ground + k * floorHeight + sill + h, top - 0.6) * (bays > 0.0 ? step(0.0, j) * step(j, bays - 1.0) : 1.0);
    float bx = max(fwidth(a), 1e-4);
    float by = max(fwidth(p.World.y), 1e-4);
    float inside = saturate((w * 0.5 - abs(xl)) / bx + 0.5) * saturate(min(yl - sill, sill + h - yl) / by + 0.5) * valid;

    // Dernières décimales du code (VilleBuildings.Encode) : le retrait de la vitre, plus 0,25 si un montant la coupe en deux. Le fond de la
    // ville (0 travée) reste peint à toute distance : ses fenêtres gardent la lumière moyenne de leurs pièces.
    float recess = max((code - wi) * 100.0 - h * 10.0, 0.0);
    float post = step(0.2475, recess);
    float4 state = RoomState(p.Seed, k, j);
    float3 light = RoomAverage(state)
        * (bays > 0.0 ? PaintedBay(state, normalize(CameraPos - p.World), n, float2(w, h), recess - 0.25 * post, post) : 0.9);

    // Rez-de-chaussée : une bande de vitrines, allumées ou fermées.
    float shopY = p.World.y;
    float cell = floor(a / 4.5);
    float3 hs = Hash33(float3(cell, p.Seed, 5.0));
    float shopBand = step(0.0, p.Trim.r) * saturate(min(shopY - 0.45, 2.8 - shopY) / by + 0.5) * saturate((abs(frac(a / 4.5) - 0.5) * 4.5 - 0.25) / bx + 0.5) * step(0.35, hs.x);
    float3 shopLight = lerp(float3(1.0, 0.75, 0.45), float3(0.85, 0.92, 1.0), step(0.6, hs.y)) * lerp(1.2, 2.4, hs.z);
#ifndef MAUS_RAYS
    // Vues d'aussi biais, les vraies vitrines se cachent derrière leurs piles : la bande s'éteint donc peu à peu, dans les trente derniers mètres
    // avant qu'elles ne la remplacent. Distance de l'œil au bout le plus proche de la façade, comme VilleKitBatch.SelectLevels ; sous un rayon,
    // un immeuble ne change jamais de niveau.
    float eye = abs(n.x) >= abs(n.z) ? CameraPos.z : CameraPos.x;
    float nearest = origin + direction * pitch * clamp((eye - origin) * direction / pitch, 0.0, bays);
    float away = length(float2(eye - nearest, dot(CameraPos - p.World, n)));
    shopLight *= bays > 0.0 ? smoothstep(PaintedFrom + 2.0, PaintedFrom + 32.0, away) : 1.0;
#endif
    float lit = max(inside, shopBand);
    light = inside > shopBand ? light : shopLight;

    m.Albedo = lerp(m.Albedo, float3(0.012, 0.013, 0.014), lit);
    m.Roughness = lerp(m.Roughness, 0.08, lit);
    m.Metallic *= 1.0 - lit;
    m.Normal = normalize(lerp(m.Normal, n, lit));
    m.Wet = lerp(m.Wet, 0.6, lit);
    m.Emissive += light * lit;
}

VilleMaterial BuildingMaterial(KitPixel input)
{
    KitPixel p = input;
    int material = (int)(input.Material + 0.5);
    if (material == MAT_GLASS)
    {
        p.Color.rgb = RoomRadiance(input, input.UV, input.Color.xy, input.Color.z, input.Extra.x, input.Extra.y);
    }
    else if (material == MAT_SHOPGLASS && input.Extra.y > 0.5 && input.Extra.y < 1.5)
    {
        p.Trim.rgb = ShopRadiance(input, input.Color.xy, input.Color.z);
    }

    VilleMaterial m = KitMaterial(p);

    PaintFacade(m, input);
    return m;
}

GBufferOut OpaquePS(KitPixel input)
{
    VilleMaterial m = BuildingMaterial(input);
    return PackMaterial(m, input.World);
}

float4 MirrorPS(KitPixel input) : SV_Target
{
    WallLite = 1.0;
    VilleMaterial m = BuildingMaterial(input);
    return float4(KitMirrorColor(m, input.World), 1.0);
}
