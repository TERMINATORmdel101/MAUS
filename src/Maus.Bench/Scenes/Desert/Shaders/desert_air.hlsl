// Benchmark MAUS, désert : poussière, mur de sable et voiles au sol (module DesertAir).
// Même organisation que la lumière volumique de la ville (ville_atmosphere.hlsl : MarchPS, SettlePS, ComposePS), écrite pour un soleil :
// marche de rayons aux trois quarts de la résolution, éclairée par le soleil voilé (épaisseur de poussière jusqu'à lui), avec l'ombre des dunes dans l'air
// (rais de lumière), l'ombre propre des volutes du mur et une diffusion multiple approchée (octaves de Wrenninge, 2015) ; historique
// reprojeté et borné ; pose en pleine résolution qui suit les bords, avec l'extinction par couleur et le grain lointain.
// Le sable soufflé : le processeur dit où et quand le vent l'arrache près de la caméra (grains en saltation et en suspension par case,
// t13), un champ de rafales au-delà ; la carte lui donne sa forme fine. La couche de saltation (une vingtaine de centimètres) est comptée
// d'un coup là où le rayon touche le sable : longues traînées qui serpentent et filent sur les pentes. Au-dessus, les grains fins en
// suspension font des filets étirés par le vent, et des panaches s'arrachent aux crêtes.
#include "desert_common.hlsli"

// Module0 : x = pas proches, y = pas dans le mur, z = pas des voiles, w = force des voiles. t14 : volutes du mur (DesertBillows).
// Module1 : x = pas de l'ombre des dunes, y = octaves de diffusion, z = force du grain lointain, w = force des panaches des crêtes.
// Module2 : z = part de l'historique.
// Module3 : xy = taille de l'image de la marche.

StructuredBuffer<uint> VeilCells : register(t0);
Texture2D<float4> MarchImage : register(t3);
Texture2D<float4> History : register(t4);
Texture2D<float4> SceneCopy : register(t5);
Texture2D<float> SceneDepth : register(t8);

// Lumière renvoyée par un grain de poussière (albédo de diffusion) : un peu de bleu absorbé, la lumière diffusée tire vers l'ocre.
static const float3 DustAlbedo = float3(0.96, 0.85, 0.68);

// Diffusion par la poussière : pic vers l'avant (g = 0,7) et un retour plus large (g = -0,25).
float DustPhase(float cosAngle, float g)
{
    float forward = (1.0 - g * g) / pow(abs(1.0 + g * g - 2.0 * g * cosAngle), 1.5);
    const float b = -0.25;
    float back = (1.0 - b * b) / pow(abs(1.0 + b * b - 2.0 * b * cosAngle), 1.5);
    return (0.8 * forward + 0.2 * back) / (4.0 * PI);
}

// ---------------------------------------------------------------------------------------------------------------
// Voiles au sol.
// ---------------------------------------------------------------------------------------------------------------

// Rafales qui passent, emportées par le vent : de 0,35 à 1,6 fois la force moyenne, sur 50 à 70 m (comme le processeur).
float GustEnvelope(float2 xz)
{
    float2 down = Downwind();
    float n = TileNoise2(float2((dot(xz, down) - AirDrift()) / 52.0 + 13.0, dot(xz, float2(down.y, -down.x)) / 70.0 + 5.0));
    return 0.35 + 1.25 * smoothstep(0.2, 0.85, n);
}

// Traînées de saltation (« serpents de sable ») : fils de 10 à 40 cm, longs de 5 à 30 m dans le sens du vent, tressés sur deux échelles,
// qui serpentent et filent à la vitesse des grains (la moitié du vent à 10 m). footprint : taille d'un pixel au sol (m) ; les fils trop
// fins pour lui se fondent dans leur moyenne (pas de scintillement au loin). Rend 0 à 1.
float SandSnakes(float2 xz, float footprint)
{
    float2 down = Downwind();
    float along = dot(xz, down);
    float side = dot(xz, float2(down.y, -down.x));
    float run = along - AirDrift() * 0.5;
    float t = SceneTime();

    // Méandres : le travers déplacé par un bruit lent qui change avec le temps (le vent tourne un peu d'une rafale à l'autre).
    float meander = (TileNoise2(float2((along - AirDrift() * 0.3) / 30.0, side / 14.0 + t * 0.03)) - 0.5) * 5.0
        + (TileNoise2(float2(run / 9.0 + 31.0, side / 4.0 + 11.0)) - 0.5) * 1.6;
    float s = side + meander;

    // Fils : là où un bruit allongé passe par sa valeur moyenne (crête d'un bruit replié), étroits ; le second, plus fin, s'y tresse.
    float thread = pow(saturate(1.0 - abs(TileNoise2(float2(run / 16.0, s / 1.6)) * 2.0 - 1.0)), 5.0);
    float braid = pow(saturate(1.0 - abs(TileNoise2(float2(run / 8.0 + 5.0, s / 0.6 + 3.0)) * 2.0 - 1.0)), 6.0);
    float pulse = TileNoise2(float2(run / 3.0 + 13.0, s / 0.5 + 7.0));
    braid = lerp(braid, 0.2, smoothstep(0.015, 0.06, footprint));
    thread = lerp(thread, 0.25, smoothstep(0.04, 0.15, footprint));
    return saturate((thread + 0.7 * braid) * (0.4 + 1.2 * pulse));
}

// Sable soufflé au loin, hors de la fenêtre du processeur : fort sur les dos exposés et près des crêtes, presque nul sur les faces
// d'avalanche abritées, au gré des rafales. Rend la part de grains en saltation (x) et en suspension (y), comme le processeur.
float2 FarVeil(float2 xz, DunePoint dune)
{
    float crest = 1.0 - dune.Lee;
    float exposure = lerp(0.3, 1.0, smoothstep(0.05, crest, dune.Phase)) * (dune.Phase > crest ? 0.2 : 1.0);
    float s = StormStrength();
    float blown = exposure * GustEnvelope(xz) * saturate(0.12 + 1.1 * s * s);
    return float2(0.45 * blown, 0.05 * blown);
}

// Part de grains soufflés en ce lieu, du processeur dans sa fenêtre, du champ au-delà, fondus sur le bord. Dans la fenêtre, à mesure
// que la tempête forcit, les traînées s'élargissent en travers du vent et se recouvrent (quatre lectures de part et d'autre), et un fond
// de voile reste entre elles : vues dans l'axe du vent, elles ne laissent plus de bandes de sable nu ; même à l'abri d'une crête, le
// sable qui retombe de son panache court au sol.
float2 BlownSand(float2 xz, DunePoint dune)
{
    float inside;
    float2 cpu = CpuVeil(xz, inside);
    float2 far = FarVeil(xz, dune);
    [branch]
    if (inside > 0.0)
    {
        float storm = StormStrength();
        float2 across = float2(Downwind().y, -Downwind().x);
        float unused;
        // Lectures en travers du vent qui s'écartent quand la tempête forcit (de 1,75 à 3,5 m, puis de 4,5 à 9 m).
        float reach = 1.0 + storm;
        float2 wide = (CpuVeil(xz + across * 2.0 * reach * 0.875, unused) + CpuVeil(xz - across * 2.0 * reach * 0.875, unused)) * 0.3
            + (CpuVeil(xz + across * 4.5 * reach, unused) + CpuVeil(xz - across * 4.5 * reach, unused)) * 0.2;
        cpu = lerp(cpu, max(cpu, wide), saturate(storm * 1.4));
        // Au plus fort, les traînées se fondent dans leur nappe : plus de bandes plus sombres de sable nu vues dans l'axe du vent.
        cpu = lerp(cpu, wide * 1.15, 0.6 * storm * storm);
        cpu = max(cpu, float2(0.9, 0.06) * storm * GustEnvelope(xz));
    }

    // Au plus fort, le champ lointain (filets qui courent sur les pentes) reprend une part de la fenêtre : le voile du processeur seul
    // y ferait une nappe laiteuse qui efface les dunes, rayée de bandes de sable nu.
    float storm2 = StormStrength() * StormStrength();
    return lerp(far, cpu, inside * (1.0 - 0.45 * storm2));
}

// Extinction du sable en suspension en un point (par mètre) : filets étirés par le vent qui filent à sa vitesse, hauts de 1 à 2 m ;
// panaches arrachés aux crêtes au-dessus des faces d'avalanche, qui s'étirent sur des dizaines de mètres et se diluent.
float VeilSigma(float3 p, DunePoint dune)
{
    float above = p.y - dune.Height;
    // Panaches comptés jusqu'à 300 m : au-delà, les pas de la marche sont trop longs pour un filet de quelques mètres.
    float crest = 1.0 - dune.Lee;
    float3 seen = p - CameraPos;
    bool lee = dune.Phase > crest && dot(seen, seen) < 90000.0;
    [branch]
    if (above > 4.0 && !lee)
    {
        return 0.0;
    }

    float2 down = Downwind();
    float along = dot(p.xz, down) - AirDrift();
    float side = dot(p.xz, float2(down.y, -down.x));
    float2 blown = BlownSand(p.xz, dune);
    float height = 0.6 + 0.06 * WindSpeed();
    float wisp = TileNoise(float3(along / 18.0, p.y / 0.8, side / 1.1)) * 0.65 + TileNoise(float3(along / 5.0 + 7.0, p.y / 0.4, side / 0.4)) * 0.35;
    float sigma = 1.2 * blown.y * exp(-max(above, 0.0) / height) * smoothstep(0.35, 0.75, wisp);

    // Saltation au-dessus de la couche comptée au sol (les plus hauts bonds) : bas et en traînées.
    sigma += 0.35 * blown.x * exp(-max(above, 0.0) / 0.3) * SandSnakes(p.xz, 0.2);

    [branch]
    if (lee)
    {
        // Le sable qui passe la crête continue en l'air au-dessus de la face (qui s'enfuit), monte un peu dans le décollement, s'étale.
        float behind = (dune.Phase - crest) * DuneWavelength;
        float level = dune.Floor + dune.Amplitude + behind * 0.04;
        float spread = 0.35 + 0.11 * behind;
        float off = (p.y - level) / spread;
        [branch]
        if (abs(off) > 3.0)
        {
            return sigma * Module0.w;
        }
        float plume = TileNoise(float3(along / 9.0, p.y / 2.5, side / 2.5)) * 0.6 + TileNoise(float3(along / 3.0 + 3.0, p.y / 0.9, side / 0.9)) * 0.4;
        float atCrest = BlownSand(p.xz - DuneAxis * behind, dune).x;
        float source = Module1.w * pow(StormStrength(), 1.2) * (0.25 + 1.5 * atCrest) * GustEnvelope(p.xz);
        // Le panache se dilue en s'étalant, et s'éteint au pied de la face (pas de coupure sur la ligne du creux).
        float fade = smoothstep(0.0, 2.0, behind) * (1.0 - smoothstep(0.6, 1.0, (dune.Phase - crest) / dune.Lee));
        sigma += 0.5 * source * fade * exp(-behind / 22.0) / (1.0 + 0.15 * behind) * exp(-off * off) * smoothstep(0.38, 0.78, plume);
    }

    return sigma * Module0.w;
}

// ---------------------------------------------------------------------------------------------------------------
// Lumière dans l'air.
// ---------------------------------------------------------------------------------------------------------------

// Ombre des dunes dans l'air : quelques lectures du sol vers le soleil (rais de lumière entre les crêtes, soleil bas).
float AirTerrainShadow(float3 p, float above)
{
    [branch]
    if (above > 45.0)
    {
        return 1.0;
    }

    float3 l = SunDir;
    float lit = 1.0;
    float s = 1.5;
    uint steps = (uint)Module1.x;
    [loop]
    for (uint i = 0; i < steps; i++)
    {
        float3 q = p + l * s;
        if (q.y > TerrainCeiling)
        {
            break;
        }

        lit = min(lit, saturate((q.y - TerrainHeight(q.xz)) / (s * 0.03) + 0.5));
        s *= 2.2;
    }

    return lit;
}

// Lumière diffusée par unité d'extinction en un point de la poussière (avant la transmission jusqu'à la caméra).
float3 InScatter(float3 p, float3 direction, float above)
{
    float mu = dot(direction, SunDir);
    float3 sun = exp(-SunDepth(p) * DustTint);
    float3 ambient = SkyAmbient(p) * 0.9 + SunColor * sun * 0.02 * saturate(1.0 - above / 60.0);
    return DustAlbedo * (SunColor * sun * DustPhase(mu, 0.7) * AirTerrainShadow(p, above) * PI + ambient);
}

struct MarchState
{
    float3 Scatter;
    float Transmittance;
};

// Un tronçon de [a, b] en steps pas resserrés près de a (puissance power), poussière et voiles. veilUntil : au-delà, les voiles sont
// comptés par le tronçon des voiles, pas ici. Le mur a sa propre marche (WallMarch).
void MarchSegment(float3 origin, float3 direction, float a, float b, uint steps, float power, float jitter, float veilUntil, bool veilOnly, inout MarchState state)
{
    if (b <= a || state.Transmittance < 1e-5)
    {
        return;
    }

    float previous = a;
    [loop]
    for (uint i = 0; i < steps; i++)
    {
        float stepEnd = a + (b - a) * pow((i + 1.0) / steps, power);
        float t = a + (b - a) * pow((i + jitter) / steps, power);
        float3 p = origin + direction * t;
        DunePoint dune = DuneAt(p.xz);
        float above = p.y - dune.Height;
        float sigma = veilOnly ? VeilSigma(p, dune) : HazeSigma(p) + (t < veilUntil ? VeilSigma(p, dune) : 0.0);
        float keep = exp(-sigma * (stepEnd - previous));
        [branch]
        if (sigma > 1e-6)
        {
            state.Scatter += state.Transmittance * InScatter(p, direction, above) * (1.0 - keep);
        }

        state.Transmittance *= keep;
        previous = stepEnd;
        if (state.Transmittance < 1e-5)
        {
            break;
        }
    }
}

// ---------------------------------------------------------------------------------------------------------------
// Mur de sable : volutes cuites (DesertBillows, t14) posées sur la face du front, qui montent en roulant.
// ---------------------------------------------------------------------------------------------------------------

Texture2D<float> WallBillows : register(t14);

// Extinction au cœur du mur (par mètre) : on n'y voit pas à plus de quelques dizaines de mètres.
static const float WallCore = 0.09;

// Avancée des volutes sur la face (m) : la tuile lue à deux tailles (1,4 et 0,5 m par texel), la seconde tournée de 37 degrés ; elles
// montent à 5 et 9 m/s (le front roule sur lui-même), portées par le front.
float BillowAt(float lateral, float y)
{
    float t = SceneTime();
    float2 big = float2(lateral, y - 5.0 * t) / (1.4 * 1024.0);
    float2 r = float2(lateral, y - 9.0 * t);
    float2 small = float2(r.x * 0.799 - r.y * 0.602, r.x * 0.602 + r.y * 0.799) / (0.5 * 1024.0) + float2(0.31, 0.57);
    return 1.4 * WallBillows.SampleLevel(LinearWrap, big, 0.0) + 0.3 * WallBillows.SampleLevel(LinearWrap, small, 0.0);
}

// Haut du mur découpé en chou-fleur (m) : la même tuile lue en travers ; les bourgeons du sommet roulent vers l'arrière. Au-delà de
// 150 m dans le mur, le haut ne change plus : pas de trou dans le cœur.
float TopBillow(float lateral, float inside)
{
    float2 c = float2(lateral, clamp(inside, -400.0, 150.0) + 4.0 * SceneTime()) / (2.0 * 1024.0) + float2(0.43, 0.19);
    return 2.0 * WallBillows.SampleLevel(LinearWrap, c, 0.0);
}

// Place d'un point par rapport au front : en travers, dans le mur (au-delà de la forme lisse et de ses lobes), hauteur, haut moyen.
struct WallPlace
{
    float Lateral;
    float Inside;
    float Y;
    float Top;
};

WallPlace WallPlaceAt(float3 p)
{
    WallPlace w;
    w.Lateral = Lateral(p);
    w.Y = p.y;
    w.Inside = UpwindDistance(p) - StormFront() - FrontBulge(w.Lateral, p.y);
    w.Top = WallHeightAt(w.Lateral) * 0.8;
    return w;
}

// Distance signée à la surface des volutes (m), positive dans le mur, au point de la place déplacé de offset (lectures de lumière : les
// lobes et le haut moyen y sont pris égaux, ils changent sur des centaines de mètres).
float WallSurface(WallPlace w, float3 offset)
{
    float2 u = Upwind();
    float lateral = w.Lateral + dot(offset.xz, float2(u.y, -u.x));
    float inside = w.Inside + dot(offset.xz, u);
    float y = w.Y + offset.y;
    float face = inside + 0.8 * BillowAt(lateral, y);
    float top = w.Top + TopBillow(lateral, inside) - y;
    return min(face, top);
}

// Bouffées dans le mur, de 5 à 40 m (0 à 1) : place dans l'air qui file avec le vent (la coordonnée vers l'amont plus le chemin de l'air)
// et monte en roulant.
float3 SwirlPlace(WallPlace w)
{
    return float3(w.Lateral, w.Y - 4.0 * SceneTime(), w.Inside + StormFront() + AirDrift());
}

float SwirlAt(float3 a)
{
    return TileNoise(a / 38.0 + 1.3) * 0.55 + TileNoise(a / 13.0 + 6.1) * 0.3 + TileNoise(a / 4.5 + 2.7) * 0.15;
}

// Extinction du mur en un point : cœur aux zones plus ou moins denses, bord franc (edge : largeur du bord, au moins un pixel), grain
// fin qui ronge le bord ; devant la face, des filets qui s'arrachent en montant, et au pied, des rideaux de poussière poussés en avant.
// near (de 0 à 1, mur à moins de 900 m) : deux grains plus fins encore, qui ne se voient que de près.
float WallDensity(WallPlace w, float edge, float near, out float surface)
{
    float t = SceneTime();
    float3 q = float3(w.Lateral, w.Y - 7.0 * t, w.Inside);
    float c = WallSurface(w, 0.0) + (TileNoise(q / 13.0) - 0.5) * 10.0 + (TileNoise(q / 4.5 + 3.3) - 0.5) * 3.5;
    [branch]
    if (near > 0.0)
    {
        c += near * ((TileNoise(q / 1.8 + 9.1) - 0.5) * 1.8 + (TileNoise(q / 0.7 + 4.4) - 0.5) * 0.7);
    }

    surface = c;
    float zones = 0.5 + 0.8 * TileNoise(q / 90.0 + 7.7);
    float sigma = WallCore * zones * smoothstep(0.0, edge, c);
    // Dans le mur, de près : des bouffées de 5 à 40 m emportées par le vent qui roulent en montant, des trous plus clairs entre elles.
    // C'est ce qu'on voit quand il a englouti la caméra.
    [branch]
    if (c > 0.0 && near > 0.0)
    {
        // Bord franc : des bouffées pleines et des poches claires, pas un brouillard tiède.
        float swirl = smoothstep(0.4, 0.62, SwirlAt(SwirlPlace(w)));
        sigma *= lerp(1.0, 0.12 + 1.75 * swirl, near * smoothstep(0.0, 25.0, c));
    }

    [branch]
    if (c < 0.0)
    {
        float wisp = TileNoise(float3(w.Lateral / 22.0, (w.Y - 12.0 * t) / 48.0, w.Inside / 16.0) + 1.7);
        [branch]
        if (near > 0.0)
        {
            wisp = lerp(wisp, wisp * 0.7 + 0.3 * TileNoise(float3(w.Lateral / 6.0, (w.Y - 14.0 * t) / 15.0, w.Inside / 5.0) + 2.9), near);
        }

        sigma += WallCore * 0.35 * exp(c / 22.0) * smoothstep(0.55, 0.85, wisp);
        float skirt = TileNoise(float3(w.Lateral / 35.0, w.Y / 12.0, (w.Inside + 24.0 * t) / 80.0) + 5.1);
        sigma += WallCore * 0.2 * exp(c / 80.0) * exp(-max(w.Y, 0.0) / 45.0) * smoothstep(0.4, 0.75, skirt);
    }

    return sigma;
}

// Lumière renvoyée par le mur en un point, par unité d'extinction. Le soleil est derrière le mur : il n'en traverse que ce qui diffuse
// depuis le sommet éclairé (glow, moindre à mesure qu'on descend), et l'ombre propre des volutes vers lui (trois lectures) ne laisse
// passer que les bords tournés vers lui, qui s'allument en liseré. Le ciel éclaire le dessus des bourgeons, pas leurs creux.
// Lectures de l'ombre : bord adouci (soft), pour que le liseré ait l'épaisseur d'un bourgeon et pas d'un trait ; de près (near), deux
// lectures de plus, à 1 et 90 m.
float3 WallLight(WallPlace w, float3 p, float3 direction, float edge, float near, float3 ambient)
{
    float mu = dot(direction, SunDir);
    float soft = edge * 2.0;
    float local = 0.0;
    float previous = 0.0;
    uint lookups = near > 0.0 ? 5u : 3u;
    [loop]
    for (uint i = 0; i < lookups; i++)
    {
        float s = near > 0.0 ? 1.0 * pow(3.1, i) : 3.0 * pow(3.2, i);
        local += WallCore * 0.7 * smoothstep(-soft, soft, WallSurface(w, SunDir * s)) * (s - previous);
        previous = s;
    }

    // Pente des volutes : normale de la face d'après la tuile (quatre lectures), celle du sommet là où il l'emporte. Le dessus d'un
    // bourgeon voit le ciel, son dessous non ; son flanc tourné vers le soleil prend le liseré.
    float2 u = Upwind();
    float3 side = float3(u.y, 0.0, -u.x);
    float e = max(edge, 2.0);
    float dl = (BillowAt(w.Lateral + e, w.Y) - BillowAt(w.Lateral - e, w.Y)) * 0.8 / (2.0 * e);
    float dy = (BillowAt(w.Lateral, w.Y + e) - BillowAt(w.Lateral, w.Y - e)) * 0.8 / (2.0 * e);
    float3 normal = normalize(-(side * dl + float3(0.0, dy, 0.0) + float3(u.x, 0.0, u.y)));
    float face = w.Inside + 0.8 * BillowAt(w.Lateral, w.Y);
    float top = w.Top + TopBillow(w.Lateral, w.Inside) - w.Y;
    normal = normalize(lerp(normal, float3(0.0, 1.0, 0.0), smoothstep(-6.0, 6.0, face - top)));
    // La pente ne vaut qu'à la surface : dans les filets devant elle et au cœur, elle serait étirée vers l'amont (éventail de traits vers
    // le point de fuite) ; on y prend une pente moyenne, tournée vers la caméra et un peu vers le ciel.
    float away = saturate(-face / 14.0) + saturate((face - 10.0) / 25.0);
    normal = normalize(lerp(normal, normalize(float3(-u.x, 0.7, -u.y)), saturate(away)));
    float sky = saturate(0.45 + 0.55 * normal.y);
    float flank = saturate(dot(normal, SunDir) + 0.15);

    // Ombre du ciel par les bourgeons au-dessus (12, 40 et 80 m) : un creux sous une volute reste sombre.
    float up = 0.0;
    [unroll]
    for (int r = 0; r < 3; r++)
    {
        float d = 12.0 * pow(3.3, r);
        up += WallCore * 0.8 * d * smoothstep(-soft, soft, WallSurface(w, float3(0.0, d, 0.0)));
    }

    float haze = HazeGround() * 420.0 * exp(-max(p.y, 0.0) / 420.0) / max(SunDir.y, 0.02);

    // Lumière qui descend du sommet, plus forte là où le mur est moins épais au-dessus (zones claires de quelques centaines de mètres) ;
    // un fond qui ne s'éteint pas, la diffusion dans un mur aussi épais.
    float glow = (exp(-max(w.Top - w.Y, 0.0) * 0.0035) + 0.08) * exp(-haze) * (0.5 + TileNoise2(float2(w.Lateral / 380.0, w.Y / 260.0) + 3.0));

    float3 light = 0.0;
    float a = 1.0;
    float b = 1.0;
    float g = 0.5;
    uint octaves = (uint)Module1.y;
    [loop]
    for (uint k = 0; k < octaves; k++)
    {
        light += a * exp(-local * b * DustTint) * DustPhase(mu, g);
        a *= 0.55;
        b *= 0.35;
        g *= 0.5;
    }

    float shade = 1.0;
    [branch]
    if (p.y < TerrainCeiling)
    {
        shade = AirTerrainShadow(p, p.y - TerrainHeight(p.xz));
    }

    float3 albedo = float3(0.92, 0.66, 0.42);
    float3 sun = SunColor * glow * light * shade * PI * (0.4 + 2.2 * flank);
    // Dans le mur, les bouffées prennent la lumière qui descend du haut : le cœur reste d'un orange sombre, mais se lit.
    float3 light3 = albedo * (sun + ambient * (0.15 + 1.1 * sky) * (0.25 + 0.75 * exp(-up * 0.6)));
    float deep = smoothstep(5.0, 30.0, face) * near;
    [branch]
    if (deep > 0.0)
    {
        // Relief des bouffées : le dessus, qui a moins de poussière au-dessus de lui, s'allume ; le dessous reste sombre.
        float3 a = SwirlPlace(w);
        float relief = saturate(0.5 + (SwirlAt(a) - SwirlAt(a + float3(0.0, 6.0, 0.0))) * 5.0);
        light3 *= lerp(1.0, 0.55 + 2.6 * relief * relief, deep);
    }

    return light3;
}

// Marche dans le mur, de from à to : l'entrée cherchée à pas égaux (premier point à moins de 90 m de la surface, panaches compris) puis
// resserrée ; l'air avant elle compté comme la poussière ; ensuite des pas qui suivent la distance à la surface, d'un pixel au bord,
// plus longs dans le cœur.
void WallMarch(float3 origin, float3 direction, float from, float to, uint steps, float jitter, float veilUntil, inout MarchState state)
{
    if (to <= from || state.Transmittance < 1e-5)
    {
        return;
    }

    // Mur proche : l'entrée part de plus loin, pour les rideaux de poussière poussés devant le pied.
    float lead = 90.0 + 70.0 * (1.0 - smoothstep(300.0, 900.0, from));
    const uint search = 40;
    float h = (to - from) / search;
    float entry = -1.0;
    [loop]
    for (uint i = 1; i <= search; i++)
    {
        float t = from + h * (i - 1.0 + jitter);
        if (WallSurface(WallPlaceAt(origin + direction * t), 0.0) > -lead)
        {
            float lo = from + h * max(i - 2.0 + jitter, 0.0);
            float hi = t;
            [unroll]
            for (int k = 0; k < 4; k++)
            {
                float mid = 0.5 * (lo + hi);
                if (WallSurface(WallPlaceAt(origin + direction * mid), 0.0) > -lead)
                {
                    hi = mid;
                }
                else
                {
                    lo = mid;
                }
            }

            entry = lo;
            break;
        }
    }

    if (entry < 0.0)
    {
        MarchSegment(origin, direction, from, to, 8u, 1.0, jitter, veilUntil, false, state);
        return;
    }

    MarchSegment(origin, direction, from, entry, 8u, 1.0, jitter, veilUntil, false, state);
    float3 ambient = lerp(SkyAmbient(origin + direction * entry), float3(0.36, 0.24, 0.14) * 0.8, 0.6) * 0.9;
    float t = entry;
    float step = 12.0;
    float surface = -lead;
    uint inside = 0;
    // Caméra engloutie : deux fois plus de pas, deux fois plus serrés, pour les bouffées qui passent devant l'objectif.
    float buried = WallShape(origin);
    uint limit = steps + (uint)(steps * buried);
    [loop]
    for (uint j = 0; j < limit && t < to; j++)
    {
        step = min(step, to - t);
        float edge = 2.0 + t * 0.0012;
        float near = 1.0 - smoothstep(500.0, 900.0, t);
        float3 p = origin + direction * (t + step * jitter);
        WallPlace w = WallPlaceAt(p);
        float sigma = WallDensity(w, edge, near, surface) + HazeSigma(p);
        float keep = exp(-sigma * step);
        [branch]
        if (sigma > 1e-5)
        {
            state.Scatter += state.Transmittance * WallLight(w, p, direction, edge, near, ambient) * (1.0 - keep);
        }

        state.Transmittance *= keep;
        t += step;
        if (state.Transmittance < 2e-3)
        {
            // Le reste du mur arrête tout, sauf un soupçon du soleil (le disque terne derrière la poussière), qui s'éteint quand le mur a
            // englouti la caméra.
            float buried = 1.0 - WallShape(origin);
            state.Transmittance = min(state.Transmittance, 1e-5 * buried * buried);
            return;
        }

        inside += surface > 0.0 ? 1u : 0u;
        step = (surface < -6.0 ? clamp(-0.35 * surface, edge, 20.0) : edge * (1.0 + 0.1 * inside)) * (1.0 - 0.6 * near) * (1.0 - 0.55 * buried);
    }

    // Pas épuisés : ce qui reste du mur, d'un coup, d'après sa forme lisse.
    if (t < to)
    {
        float rest = min(to - t, 400.0);
        state.Transmittance *= exp(-WallCore * 0.7 * rest * WallShape(origin + direction * (t + 0.5 * rest)));
    }
}

// Couche de saltation au point où le rayon touche le sable : son épaisseur (20 cm) traversée de biais, plus longue quand le rayon rase la
// pente ; une seule lecture, éclairée comme l'air juste au-dessus du sol.
void SaltationSheet(float3 origin, float3 direction, float span, inout MarchState state)
{
    float3 p = origin + direction * span;
    DunePoint dune = DuneAt(p.xz);
    const float e = 0.6;
    float hx = TerrainHeight(p.xz + float2(e, 0.0)) - TerrainHeight(p.xz - float2(e, 0.0));
    float hz = TerrainHeight(p.xz + float2(0.0, e)) - TerrainHeight(p.xz - float2(0.0, e));
    float3 n = normalize(float3(-hx, 2.0 * e, -hz));
    float graze = max(-dot(direction, n), 0.15);

    // Taille d'un pixel de la marche au sol, en travers du vent (les traînées s'y lisent ; le long du vent, elles sont longues).
    float footprint = span * 2.0 / (Proj[1][1] * Module3.y);
    float2 blown = BlownSand(p.xz, dune);
    float snakes = SandSnakes(p.xz, footprint);
    // Sous la tempête, la lumière vient de partout : le sable soufflé ne se lit plus en contre-jour mais en voile clair qui couvre les
    // rides ; plus épais à mesure qu'elle forcit.
    float storm = 1.0 + 2.0 * StormStrength();
    // Les fils se cassent en bouts inégaux (pas de longs traits raides) ; vus de biais, ils ne virent pas au blanc plein.
    float2 down = Downwind();
    float pieces = smoothstep(0.2, 0.7, TileNoise2(float2((dot(p.xz, down) - AirDrift() * 0.5) / 5.0 + 3.0, dot(p.xz, float2(down.y, -down.x)) / 2.2 + 8.0)));
    // Au plus fort de la tempête, une nappe continue court entre les fils.
    float sheet = lerp(snakes * (0.35 + 0.65 * pieces), 0.5, 0.75 * StormStrength() * StormStrength());
    float depth = Module0.w * 0.25 * storm * blown.x * sheet * (0.6 + 0.4 * GustEnvelope(p.xz)) / graze;
    float keep = exp(-min(depth, 0.6));
    [branch]
    if (keep < 0.999)
    {
        // Grains de sable entiers, pas de la poussière fine : ils gardent la couleur du sable.
        float3 q = p + n * 0.1;
        float3 sand = float3(0.74, 0.64, 0.52);
        state.Scatter += state.Transmittance * InScatter(q, direction, 0.1) * sand * (1.0 - keep);
        state.Transmittance *= keep;
    }
}

// Rayon d'un pixel de l'image de la marche, posé sur l'image entière (comme la ville) : l'historique se relit à l'endroit exact.
float2 MarchUV(int2 marchPixel)
{
    return (marchPixel + 0.5) / Module3.xy;
}

int2 FullPixelAt(float2 uv)
{
    return min(int2(uv * Resolution), int2(Resolution) - 1);
}

float4 MarchPS(FullscreenOut input) : SV_Target
{
    float2 uv = MarchUV(int2(input.Position.xy));
    float depth = SceneDepth.Load(int3(FullPixelAt(uv), 0));
    float3 direction = ViewRayDirection(uv);
    bool sky = depth >= 1.0;
    float span = sky ? SkyDistance : distance(WorldFromDepth(uv, depth), CameraPos);
    float3 origin = CameraPos;
    float jitter = InterleavedNoise(input.Position.xy);

    // Le mur : tranche du rayon où il peut se trouver, d'après la distance vers l'amont et sa hauteur.
    float q0 = UpwindDistance(origin);
    float dq = dot(direction.xz, Upwind());
    float wallFrom = span;
    float wallTo = span;
    if (dq > 1e-3)
    {
        wallFrom = max((StormFront() - 600.0 - q0) / dq, 0.0);
        wallTo = (StormFront() + 1400.0 - q0) / dq;
        if (direction.y > 0.0)
        {
            wallTo = min(wallTo, (WallTop() * 1.7 - origin.y) / direction.y);
        }

        wallFrom = min(wallFrom, span);
        wallTo = clamp(wallTo, wallFrom, span);
    }

    // Tranche des voiles : la fin du rayon, là où il passe à moins de 3 m du sol (sol pris plat), pour un rayon qui touche le sol.
    float veilFrom = sky ? span : max(span - 3.0 / max(-direction.y, 0.015), 0.0);
    float nearEnd = min(min(span, 160.0), wallFrom);

    MarchState state;
    state.Scatter = 0.0;
    state.Transmittance = 1.0;
    MarchSegment(origin, direction, 0.0, nearEnd, (uint)Module0.x, 1.7, jitter, veilFrom, false, state);
    MarchSegment(origin, direction, nearEnd, wallFrom, 14u, 1.3, jitter, veilFrom, false, state);
    WallMarch(origin, direction, wallFrom, wallTo, (uint)Module0.y, jitter, veilFrom, state);
    MarchSegment(origin, direction, wallTo, span, 6u, 1.0, jitter, veilFrom, false, state);
    MarchSegment(origin, direction, veilFrom, span, (uint)Module0.z, 0.7, jitter, span, true, state);
    [branch]
    if (!sky && span < 1500.0)
    {
        SaltationSheet(origin, direction, span, state);
    }

    return float4(state.Scatter, state.Transmittance);
}

// Historique : même règle que la ville, le point vu par ce pixel reprojeté dans l'image précédente, borné par son voisinage.
float4 SettlePS(FullscreenOut input) : SV_Target
{
    int2 pixel = int2(input.Position.xy);
    int2 size = int2(Module3.xy);
    float4 current = MarchImage.Load(int3(pixel, 0));
    float4 m1 = 0.0;
    float4 m2 = 0.0;
    [unroll]
    for (int y = -1; y <= 1; y++)
    {
        [unroll]
        for (int x = -1; x <= 1; x++)
        {
            float4 v = MarchImage.Load(int3(clamp(pixel + int2(x, y), 0, size - 1), 0));
            m1 += v;
            m2 += v * v;
        }
    }

    m1 /= 9.0;
    float4 deviation = sqrt(max(m2 / 9.0 - m1 * m1, 0.0));
    if (Module2.z <= 0.0)
    {
        return current;
    }

    float2 uv = MarchUV(pixel);
    float depth = SceneDepth.Load(int3(FullPixelAt(uv), 0));
    float3 world = depth >= 1.0 ? CameraPos + ViewRayDirection(uv) * SkyDistance : WorldFromDepth(uv, depth);
    float4 clip = mul(float4(world, 1.0), PrevViewProjNoJitter);
    float2 before = clip.xy / clip.w * float2(0.5, -0.5) + 0.5;
    if (clip.w <= 0.0 || any(before <= 0.0) || any(before >= 1.0))
    {
        return current;
    }

    float4 history = History.SampleLevel(LinearClamp, before, 0.0);
    float4 lo = min(m1 - deviation * 1.25, current);
    float4 hi = max(m1 + deviation * 1.25, current);
    return lerp(current, clamp(history, lo, hi), Module2.z);
}

float SeenDistance(int2 pixel)
{
    float depth = SceneDepth.Load(int3(pixel, 0));
    return depth >= 1.0 ? 1e5 : distance(WorldFromDepth((pixel + 0.5) * InvResolution, depth), CameraPos);
}

// Pose en pleine résolution (comme la ville) : neuf voisins de l'image de la marche, pondérés par l'écart et par la distance ; puis
// l'extinction par couleur et le grain lointain, qui mange le fond sans voile lisse.
float4 ComposePS(FullscreenOut input) : SV_Target
{
    int2 pixel = int2(input.Position.xy);
    int2 size = int2(Module3.xy);
    float depth = SceneDepth.Load(int3(pixel, 0));
    float3 direction = ViewRayDirection(input.UV);
    bool sky = depth >= 1.0;
    float end = sky ? SkyDistance : distance(WorldFromDepth(input.UV, depth), CameraPos);
    float seen = sky ? 1e5 : end;

    float2 scale = Module3.xy * InvResolution;
    int2 base = min(int2((pixel + 0.5) * scale), size - 1);
    float spread = 1.2 * scale.y * scale.y;
    float4 sum = 0.0;
    float total = 0.0;
    float4 nearest = 0.0;
    float closest = 1e9;
    [unroll]
    for (int y = -1; y <= 1; y++)
    {
        [unroll]
        for (int x = -1; x <= 1; x++)
        {
            int2 h = clamp(base + int2(x, y), 0, size - 1);
            float2 at = MarchUV(h);
            float other = SeenDistance(FullPixelAt(at));
            float4 v = History.Load(int3(h, 0));
            float2 offset = at * Resolution - (pixel + 0.5);
            float gap = abs(other - seen);
            float relative = gap / (seen * 0.04 + 0.15);
            float w = exp(-dot(offset, offset) * spread) * exp(-relative * relative);
            sum += v * w;
            total += w;
            if (gap < closest)
            {
                closest = gap;
                nearest = v;
            }
        }
    }

    float4 fog = total > 1e-4 ? sum / total : nearest;
    float3 scatter = fog.rgb;
    float transmittance = saturate(fog.a);

    // Grain lointain : la poussière s'y lit en grain, à l'échelle de quelques pixels, accroché au monde.
    float grainForce = sky ? 0.0 : Module1.z * smoothstep(40.0, 600.0, end);
    if (grainForce > 0.0)
    {
        float distanceSeen = min(end, 3000.0);
        float meters = distanceSeen * 2.0 / (Proj[1][1] * Resolution.y);
        float level = log2(max(meters * 2.2, 1e-3));
        float whole = floor(level);
        float3 anchor = CameraPos + direction * distanceSeen;
        float fine = ValueNoise(anchor / exp2(whole));
        float coarse = ValueNoise(anchor / exp2(whole + 1.0) + float3(7.1, 3.3, 1.9));
        float grain = lerp(fine, coarse, level - whole) - 0.5;
        float k = 1.0 + grainForce * grain * 1.05;
        scatter *= k;
        transmittance = saturate(1.0 - (1.0 - transmittance) * k);
    }

    float3 scene = SceneCopy.Load(int3(pixel, 0)).rgb;
    float3 through = pow(max(transmittance, 1e-9), DustTint);
    return float4(scene * through + scatter, 1.0);
}

// Voiles du processeur : grille de cases (bas : grains en saltation ; haut : grains fins en suspension) vers une texture, en part des
// grains de la case, adoucie sur 5 × 5 cases (poids binomiaux) : le compte d'une case est bruité, la forme fine vient de la carte.
float4 CopyVeilPS(FullscreenOut input) : SV_Target
{
    int2 cell = int2(input.Position.xy);
    int2 size = int2(VeilSize.xy);
    static const float weights[5] = { 1.0, 4.0, 6.0, 4.0, 1.0 };
    float2 sum = 0.0;
    [unroll]
    for (int y = -2; y <= 2; y++)
    {
        [unroll]
        for (int x = -2; x <= 2; x++)
        {
            int2 c = clamp(cell + int2(x, y), 0, size - 1);
            uint packed = VeilCells[c.y * size.x + c.x];
            sum += float2(packed & 0xFFFFu, packed >> 16) * (weights[x + 2] * weights[y + 2]);
        }
    }

    return float4(sum * (VeilSize.z / 256.0), 0.0, 1.0);
}
