// Benchmark MAUS, ville : lancer de rayons dans la vraie géométrie de la rue, par les unités de calcul ordinaires de la carte (modèle 5.0,
// Direct3D 11 et 12, aucune unité dédiée). VilleRayScene range au chargement toute la ville dans un seul tampon : l'arbre des boîtes, les
// triangles, les faces des maillages et les pièces placées (VilleRayTree, VilleRayGeometry, même ordre). Le sol n'y est pas : la chaussée
// et les trottoirs sont des plans, coupés par le calcul (RayGround).
#ifndef MAUS_VILLE_RAYS_HLSLI
#define MAUS_VILLE_RAYS_HLSLI
#include "ville_common.hlsli"

// Élément 0 : premiers éléments des noeuds, des triangles, des faces et des pièces ; élément 1 : première enseigne, nombre de triangles.
StructuredBuffer<uint4> RayData : register(t0);

// Pile de la marche : profondeur la plus grande de l'arbre (VilleRayTree.DepthMost).
#define RAY_STACK 48
#define RAY_LEAF 0x80000000u

// Ce qu'un rayon touche, à la place d'un numéro de triangle.
#define RAY_NOTHING 0xFFFFFFFFu
#define RAY_GROUND 0xFFFFFFFEu

// Marques d'un triangle (VilleRayGeometry) ; au-dessus des huit premiers bits, la sorte de sa matière (ville_rays_list.hlsli).
#define RAY_LAMP 1u
#define RAY_GLASS 2u

// Portée d'un rayon : au-delà, la brume a tout pris.
static const float RayFar = 600.0;

struct RayHit
{
    float Distance;
    uint Triangle;      // RAY_NOTHING, RAY_GROUND, ou un numéro
    float2 Weight;      // poids du deuxième et du troisième sommet
    uint Visited;       // noeuds lus, pour la vue d'essai
};

// Marche dans l'arbre : à chaque noeud, les boîtes des deux enfants d'un coup, le plus proche d'abord, l'autre sur la pile. nearest faux :
// le premier triangle trouvé suffit (occlusion). Les dos des triangles ne comptent pas, comme au dessin. Même marche que VilleRayTree.Cast.
RayHit RayMarch(float3 origin, float3 direction, float most, bool nearest)
{
    RayHit hit;
    hit.Distance = most;
    hit.Triangle = RAY_NOTHING;
    hit.Weight = 0.0;
    hit.Visited = 0u;

    uint2 first = RayData[0].xy;
    float3 inverse = 1.0 / float3(
        abs(direction.x) > 1e-9 ? direction.x : 1e-9,
        abs(direction.y) > 1e-9 ? direction.y : 1e-9,
        abs(direction.z) > 1e-9 ? direction.z : 1e-9);
    uint stack[RAY_STACK];
    uint depth = 0u;
    uint node = 0u;
    bool going = true;
    [loop]
    while (going)
    {
        bool descend = false;
        if (node < RAY_LEAF)
        {
            hit.Visited++;
            uint at = first.x + node * 4u;
            float4 left = asfloat(RayData[at]);
            float4 right = asfloat(RayData[at + 1u]);
            float4 z = asfloat(RayData[at + 2u]);
            uint2 children = RayData[at + 3u].xy;
            left = (left - origin.xxyy) * inverse.xxyy;
            right = (right - origin.xxyy) * inverse.xxyy;
            z = (z - origin.zzzz) * inverse.zzzz;
            float enterLeft = max(max(min(left.x, left.y), min(left.z, left.w)), max(min(z.x, z.y), 0.0));
            float leaveLeft = min(min(max(left.x, left.y), max(left.z, left.w)), min(max(z.x, z.y), hit.Distance));
            float enterRight = max(max(min(right.x, right.y), min(right.z, right.w)), max(min(z.z, z.w), 0.0));
            float leaveRight = min(min(max(right.x, right.y), max(right.z, right.w)), min(max(z.z, z.w), hit.Distance));
            bool goLeft = enterLeft <= leaveLeft;
            bool goRight = enterRight <= leaveRight;
            if (goLeft && goRight)
            {
                bool swap = enterRight < enterLeft;
                stack[depth] = swap ? children.x : children.y;
                depth++;
                node = swap ? children.y : children.x;
                descend = true;
            }
            else if (goLeft || goRight)
            {
                node = goLeft ? children.x : children.y;
                descend = true;
            }
        }
        else
        {
            uint i = first.y + (node & 0x07FFFFFFu) * 3u;
            uint end = i + ((node >> 27) & 15u) * 3u;
            [loop]
            for (; i < end; i += 3u)
            {
                // T. Möller et B. Trumbore (1997), sans division avant d'être sûr.
                float3 a = asfloat(RayData[i].xyz);
                float3 ab = asfloat(RayData[i + 1u].xyz);
                float3 ac = asfloat(RayData[i + 2u].xyz);
                float3 p = cross(direction, ac);
                float det = dot(ab, p);
                float3 s = origin - a;
                float u = dot(s, p);
                float3 q = cross(s, ab);
                float v = dot(direction, q);
                float t = dot(ac, q);
                if (det > 0.0 && u >= 0.0 && v >= 0.0 && u + v <= det && t > 0.0 && t < hit.Distance * det)
                {
                    float scale = 1.0 / det;
                    hit.Distance = t * scale;
                    hit.Triangle = (i - first.y) / 3u;
                    hit.Weight = float2(u, v) * scale;
                }
            }
        }

        if (!descend)
        {
            going = depth > 0u && (nearest || hit.Triangle == RAY_NOTHING);
            if (going)
            {
                depth--;
                node = stack[depth];
            }
        }
    }

    return hit;
}

// Hauteur du sol : la chaussée à 0, les trottoirs de la rue et des deux rues transversales à la hauteur de StreetShape (VilleStreet.Boxes).
static const float2 RayCrossStreets = float2(168.0, 340.0);

bool RayOnSidewalk(float2 p)
{
    float2 gap = abs(p.yy - RayCrossStreets);
    float cross = min(gap.x, gap.y);
    float side = abs(p.x);
    float road = StreetShape.x;
    float facade = StreetShape.w;
    return side < facade ? side >= road && cross >= road : cross >= road && cross < facade;
}

// Le sol, coupé par le calcul : le dessus du trottoir s'il est là, sinon la chaussée. La face des bordures est dans l'arbre (granit).
void RayGround(float3 origin, float3 direction, inout RayHit hit)
{
    if (direction.y > -1e-6)
    {
        return;
    }

    float top = (StreetShape.y - origin.y) / direction.y;
    float3 at = origin + direction * top;
    float t = top > 1e-3 && RayOnSidewalk(at.xz) ? top : -origin.y / direction.y;
    if (t > 1e-3 && t < hit.Distance)
    {
        hit.Distance = t;
        hit.Triangle = RAY_GROUND;
        hit.Weight = 0.0;
    }
}

// Tout ce qu'un rayon peut toucher : la géométrie, puis le sol.
RayHit RayCast(float3 origin, float3 direction, float most)
{
    RayHit hit = RayMarch(origin, direction, most, true);
    RayGround(origin, direction, hit);
    return hit;
}

// Vrai si quelque chose se trouve sur le trajet : ombre, visibilité d'une source.
bool RayBlocked(float3 origin, float3 direction, float most)
{
    return RayMarch(origin, direction, most, false).Triangle != RAY_NOTHING;
}

#endif
