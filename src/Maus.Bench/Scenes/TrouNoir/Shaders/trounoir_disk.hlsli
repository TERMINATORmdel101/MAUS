// Benchmark MAUS, trou noir : le disque d'accrétion, en volume. Densité = profil du rayon × grille du processeur (amas, arcs,
// épaisseur réelle des particules) × turbulence fine qui tourne avec le gaz (volutes, filaments chauds, bandes froides). Lumière :
// corps noir à la température de Shakura et Sunyaev, vue après les décalages Doppler et gravitationnel ; l'éclat est celui du corps
// noir vu (le spectre décalé d'un corps noir est encore un corps noir), dynamique comprimée pour l'écran. Écrit pour MAUS.
#ifndef TROUNOIR_DISK_HLSLI
#define TROUNOIR_DISK_HLSLI

#include "trounoir_common.hlsli"

// Éclat du disque à sa température maximale, vu sans décalage, en multiple de DiskLight.y.
static const float DiskGlow = 4.5;
// Compression de la dynamique : la luminance visible du corps noir varie ici comme T⁵ à T⁶ ; on en garde la puissance 0,75
// (le côté qui s'éloigne et le bord extérieur restent visibles, en rouge sombre et en orange).
static const float DiskContrast = 0.75;
// Température au maximum, en part de DiskLight.x : palette voulue, blanc-jaune au bord intérieur (plus blanc du côté qui vient
// vers nous), orange puis rouge sombre vers l'extérieur et du côté qui s'éloigne.
static const float DiskKelvin = 0.68;
// Opacité du gaz, en multiple de DiskLight.w : le disque est épais optiquement, on voit sa surface et ses trous.
static const float DiskOpacity = 2.2;

// Flux de Shakura et Sunyaev sans couple au bord intérieur, ramené à 1 à son maximum (r = 49/36 du bord intérieur).
float DiskFlux(float r)
{
    float x = DiskShape.x / r;
    return max(x * x * x * (1.0 - sqrt(x)), 0.0) / 0.05669;
}

// Densité de surface : bord intérieur adouci, gaz plus mince qui tombe sous la dernière orbite stable, bord extérieur effiloché
// (edge décale le bord selon les volutes).
float DiskProfile(float r, float edge)
{
    float inner = smoothstep(DiskShape.x - 0.4, DiskShape.x + 1.0, r);
    float plunge = 0.06 * smoothstep(1.5, DiskShape.x, r) * (1.0 - inner);
    float outer = 1.0 - smoothstep(DiskShape.y * 0.6, DiskShape.y * 1.2, r * edge);
    // Nul avant 1,25 fois le bord extérieur, où la marche cesse de lire le disque (sinon gaz coupé net là où les volutes l'étirent).
    outer *= 1.0 - smoothstep(DiskShape.y * 0.9, DiskShape.y * 1.2, r);
    return (inner + plunge) * outer * pow(r / DiskShape.x, -0.6);
}

float4 UnpackCell(uint2 v)
{
    return float4(f16tof32(v.x), f16tof32(v.x >> 16), f16tof32(v.y), f16tof32(v.y >> 16));
}

// Grille du processeur, en bilinéaire (déjà floutée sur 3 × 3 cases par le processeur ; un lissage en S y dessinait des marches) :
// x = densité relative à l'anneau, y = chauffage, z = hauteur moyenne, w = épaisseur (en H).
float4 GridAt(float r, float phi)
{
    if (SimInfo.y < 0.5)
    {
        return float4(1.0, 0.3, 0.0, 0.7);
    }

    float rings = GridInfo.x;
    float sectors = GridInfo.y;
    float fr = (log(r) - GridInfo.z) * GridInfo.w * rings - 0.5;
    float r0 = clamp(floor(fr), 0.0, rings - 2.0);
    float tr = saturate(fr - r0);
    float fs = frac(phi / TAU) * sectors - 0.5;
    float s0f = floor(fs);
    float ts = fs - s0f;
    uint count = (uint)sectors;
    uint s0 = (uint)(s0f + sectors) % count;
    uint s1 = (s0 + 1u) % count;
    uint row0 = (uint)r0 * count;
    uint row1 = row0 + count;
    float4 a = UnpackCell(DiskGrid[row0 + s0]);
    float4 b = UnpackCell(DiskGrid[row0 + s1]);
    float4 c = UnpackCell(DiskGrid[row1 + s0]);
    float4 d = UnpackCell(DiskGrid[row1 + s1]);
    return lerp(lerp(a, b, ts), lerp(c, d, ts), tr);
}

// Turbulence, dans une texture qui fait le tour du disque : deux couches qui tournent avec le gaz à la vitesse képlérienne de leur
// rayon, chacune née puis effacée en DiskLife secondes, décalées d'une demi-vie. La vie est la même à tous les rayons : une vie qui
// dépend du rayon met chaque anneau à une autre phase, et l'écart de phase entre deux anneaux voisins grandit avec le temps (à t = 90,
// motif cisaillé presque en travers de l'orbite : peigne vu par la tranche, voile sur le gaz proche). Ici le cisaillement reste
// celui d'une vie, la rotation différentielle l'étire en spirale. Lecture anisotrope : gradA et gradB sont l'empreinte du pas (le long
// du rayon) et du pixel, en texels. x = volutes, y = filaments, z = bandes, w = grain.
static const float DiskLife = 4.5;

float4 DiskTurbulence(float r, float phi, float yRel, float tilt, float graze, float2 gradA, float2 gradB)
{
    float omega = KeplerOmega(r);
    // Chaque hauteur lit un autre endroit de la texture : vu par la tranche (tilt 1), le gaz fait des grumeaux et non des colonnes ;
    // vu de haut (tilt 0), la couche reste cohérente sur sa hauteur, sinon le rayon qui la traverse mêle plusieurs motifs (voile).
    // Le glissement en rayon change de sens d'un endroit à l'autre : un sens unique alignait les grumeaux en dents ou en chevrons.
    // Glissement le long de l'orbite modéré (0,04 empilait des contours décalés : rides en bas à gauche à t = 90). En rasant
    // (graze), le dessus et le dessous de la couche lisent deux endroits éloignés : vus de part et d'autre du pli de la tranche,
    // ils ne se répondent plus en miroir (chevrons au bord lointain à t = 5 et 30).
    float swirl = sin(3.0 * phi + 9.0 * log(r));
    float2 lift = float2(0.03, 0.004 * swirl) * (yRel * tilt);
    lift.x += 0.2 * graze * smoothstep(-0.8, 0.8, yRel);
    float2 base = float2(0.0, log(r) * NoiseInfo.y) + lift;
    float4 sum = 0.0;
    float4 weighted = 0.0;
    float energy = 0.0;
    float strongest = 0.0;
    [unroll]
    for (int k = 0; k < 2; k++)
    {
        float clock = Time / DiskLife + 0.5 * k;
        float epoch = floor(clock);
        float f = clock - epoch;
        float weight = 1.0 - abs(2.0 * f - 1.0);
        float comoving = phi - omega * f * DiskLife;
        float2 offset = float2(Hash11(epoch * 1.37 + k * 17.0), Hash11(epoch * 2.71 + k * 5.0 + 3.0));
        float2 uv = base + float2(comoving / TAU * NoiseInfo.x, 0.0) + offset;
        float4 n = DiskNoise.SampleGrad(AnisoWrap, uv, gradA, gradB);
        sum += weight * (n - 0.5);
        weighted += weight * n;
        energy += weight * weight;
        strongest = max(strongest, weight);
    }

    // Volutes et grain : mélange à variance constante (deux bruits mêlés à parts égales perdent du contraste, ce qui dessinait des
    // anneaux). Crêtes : chaque couche garde ses lignes entières pendant le fondu (leur moyenne est basse, le mélange précédent les éteignait).
    float4 smooth = saturate(0.5 + sum * rsqrt(max(energy, 0.25)));
    float4 ridges = saturate(weighted / max(strongest, 0.5));
    return float4(smooth.x, ridges.y, ridges.z, smooth.w);
}

// Un pas de la marche dans le disque : longueur ds, au point p, rayon remonté dans la direction dir (la lumière va vers -dir).
void DiskSample(float3 p, float3 dir, float ds, float footprint, inout float3 light, inout float transmittance)
{
    float r = length(p.xz);
    if (DiskProfile(r, 0.85) <= 1e-4)
    {
        return;
    }

    float H = DiskHalfThickness(r);
    float phi = atan2(p.z, p.x);
    float4 grid = GridAt(r, phi - KeplerOmega(r) * SimInfo.x);
    float yRel = p.y / H;
    // Hors de la couche de gaz (plus de 3,7 écarts types même bosselée) : rien à lire, la texture coûte cher.
    if (abs(yRel - 0.35 * grid.z) > 3.2)
    {
        return;
    }

    // Empreinte dans le plan du disque, en texels : le long du rayon (le quart du pas, contre les marches sans flouter le gaz qui
    // défile), et en travers (le pixel ; la lentille qui resserre l'image n'est pas comptée).
    float2 radial = p.xz / max(r, 1e-3);
    float2 tangent = float2(-radial.y, radial.x);
    float planar = length(dir.xz);
    float2 along = planar > 1e-4 ? dir.xz / planar : tangent;
    float2 across = float2(-along.y, along.x);
    float pixel = max(footprint, 1e-4);
    // Rayon rasant et dans le sens de l'orbite (bord lointain, vu par la tranche) : le détail en rayon y dessine des pointes
    // empilées (chevrons) ; on le lit plus flou en travers. Empreinte de deux texels au moins : le gaz le plus proche, très agrandi,
    // garde des bords doux.
    float graze = smoothstep(0.32, 0.08, abs(dir.y));
    float lengthA = max(pixel, 0.25 * ds * planar);
    float endOn = graze * smoothstep(0.7, 0.95, abs(dot(along, tangent)));
    float2 perUnit = float2(NoiseInfo.x / TAU, NoiseInfo.y) / r;
    float2 gradA = float2(dot(along, tangent), dot(along, radial)) * perUnit * lengthA;
    float2 gradB = float2(dot(across, tangent), dot(across, radial)) * perUnit * pixel * (1.0 + 8.0 * endOn);
    float minimum = 2.0 / NoiseInfo.w;
    gradA *= max(1.0, minimum / max(length(gradA), 1e-7));
    gradB *= max(1.0, minimum / max(length(gradB), 1e-7));
    float tilt = smoothstep(0.75, 0.25, abs(dir.y));
    float4 turb = DiskTurbulence(r, phi, yRel, tilt, graze, gradA, gradB);

    float profile = DiskProfile(r, 1.0 + 0.3 * (turb.x - 0.5));
    if (profile <= 1e-4)
    {
        return;
    }

    // Formes : volutes (amas et trous, on voit au travers), filaments chauds en crêtes fines, bandes froides sombres et opaques.
    // Seuils élargis vu de biais : un seuil étroit sur une couche vue en oblique empile des contours nets (bords de roche).
    float soft = 0.25 * tilt;
    float volutes = smoothstep(0.35 - soft, 0.65 + soft, turb.x);
    float filament = smoothstep(0.45, 0.95, turb.y);
    float lane = smoothstep(0.55 - soft, 0.9 + 0.4 * soft, turb.z);
    float grain = turb.w - 0.5;

    // Épaisseur et hauteur vues par les particules ; surface bosselée par les volutes, plus fine que le gaz qui la porte.
    float width = 0.55 + 0.25 * saturate(grid.w);
    float yc = (yRel - 0.35 * grid.z + 0.35 * (turb.x - 0.5) + 0.15 * grain) / width;
    float vertical = exp(-0.5 * yc * yc);
    float clump = 0.5 + 0.5 * min(grid.x, 3.0);
    float structure = (0.08 + 1.5 * volutes) * (0.6 + 0.9 * filament + 0.8 * lane) * (1.0 + 0.5 * grain);
    float density = profile * vertical * clump * structure;
    if (density <= 1e-5)
    {
        return;
    }

    // Température émise : Shakura et Sunyaev, relevée par le chauffage des particules (amas récents, zones agitées), plus chaude
    // dans les filaments, plus froide dans les bandes. Écarts modérés : l'éclat suit T⁴ environ, une bande à −30 % devenait une
    // fissure noire aux bords nets sur le gaz proche (t = 90, à gauche).
    float heat = min(grid.y, 6.0);
    float peak = DiskLight.x * DiskKelvin;
    float emitted = peak * pow(max(DiskFlux(r), 0.0016), 0.25)
        * (1.0 + 0.05 * heat) * (1.0 + 0.15 * filament - 0.15 * lane + 0.05 * grain);

    // Gaz en orbite (sens direct vu d'en haut) ; vitesse vue par un observateur immobile, bornée dans la chute sous la dernière orbite.
    float3 velocity = float3(-p.z, 0.0, p.x) / max(r, 1e-3);
    float beta = min(sqrt(0.5 / max(r - 1.0, 0.5)), 0.72);
    float gamma = rsqrt(1.0 - beta * beta);
    float cosine = dot(velocity, -dir);
    float g = sqrt(saturate(1.0 - 1.0 / r)) / (gamma * (1.0 - beta * cosine));

    // Corps noir vu à g T : couleur et luminance visible vraies (DiskLight.z n'est plus lu), rapportées au maximum émis, comprimées.
    float4 seen = BlackBody(emitted * g);
    float reference = BlackBody(peak).w;
    float brightness = DiskLight.y * DiskGlow * pow(seen.w / max(reference, 1e-12), DiskContrast);
    float3 source = seen.rgb * brightness;

    float tau = DiskLight.w * DiskOpacity * density / H * ds;
    float absorbed = 1.0 - exp(-tau);
    light += transmittance * absorbed * source;
    transmittance *= 1.0 - absorbed;
}

#endif
