using System.Numerics;

namespace Maus.Bench.Scenes.Ville;

/// <summary>Bruit et tirages : mêmes valeurs à chaque lancement et sur tout PC, sans état, utilisables depuis tous les fils.</summary>
internal static class VilleCpuNoise
{
    public static uint Hash(uint x)
    {
        x = (x * 747796405u) + 2891336453u;
        var w = ((x >> (int)((x >> 28) + 4u)) ^ x) * 277803737u;
        return (w >> 22) ^ w;
    }

    /// <summary>Tirage de 0 (compris) à 1 (exclu).</summary>
    public static float Unit(uint x) => (Hash(x) >> 8) * (1f / 16777216f);

    /// <summary>Bruit de valeur en deux dimensions, de 0 à 1, à interpolation douce.</summary>
    public static float Value(float x, float y, uint seed)
    {
        var fx = MathF.Floor(x);
        var fy = MathF.Floor(y);
        var ix = (uint)(int)fx;
        var iy = (uint)(int)fy;
        var tx = x - fx;
        var ty = y - fy;
        tx = tx * tx * (3f - (2f * tx));
        ty = ty * ty * (3f - (2f * ty));
        var a = Corner(ix, iy, seed);
        var b = Corner(ix + 1u, iy, seed);
        var c = Corner(ix, iy + 1u, seed);
        var d = Corner(ix + 1u, iy + 1u, seed);
        return a + ((b - a) * tx) + ((c - a) * ty) + ((a - b - c + d) * tx * ty);
    }

    /// <summary>Ajoute une valeur au total de contrôle d'une ligne de calcul.</summary>
    public static ulong Mix(ulong sum, float value) => (sum * 1099511628211UL) ^ BitConverter.SingleToUInt32Bits(value);

    private static float Corner(uint x, uint y, uint seed) => Unit((x * 1597334677u) ^ Hash((y * 3812015801u) ^ seed));
}

/// <summary>
/// Charge de mesure : la ville vue par le processeur. Champ de hauteur (toits, trottoirs, enseignes, têtes de lampadaires) et parcelle
/// sous chaque case, déduits du plan commun. Ne sert qu'à la charge de mesure : elle lit les parcelles et les enseignes, qui changent
/// en mode léger, et la partie fixe ne doit pas en dépendre.
/// </summary>
internal sealed class VilleCpuCity
{
    public const float XMin = -16f;
    public const float Cell = 0.125f;
    public const int Width = 256;

    public VilleCpuCity(VilleLayout layout)
    {
        Rows = (int)((VilleLayout.StreetEnd - VilleLayout.StreetStart) / Cell);
        Height = new float[Width * Rows];
        Lot = new short[Width * Rows];
        Array.Fill(Lot, (short)-1);
        Lots = [.. layout.Lots];
        FillGround();
        FillLots();
        FillDetails(layout);
    }

    public int Rows { get; }

    /// <summary>Hauteur du premier obstacle qu'une goutte rencontre en tombant.</summary>
    public float[] Height { get; }

    /// <summary>Numéro de parcelle, -1 hors des immeubles.</summary>
    public short[] Lot { get; }

    public VilleLot[] Lots { get; }

    public int IndexOf(float x, float z)
    {
        var column = Math.Clamp((int)MathF.Floor((x - XMin) / Cell), 0, Width - 1);
        var row = Math.Clamp((int)MathF.Floor((z - VilleLayout.StreetStart) / Cell), 0, Rows - 1);
        return (row * Width) + column;
    }

    private void FillGround()
    {
        for (var row = 0; row < Rows; row++)
        {
            var z = VilleLayout.StreetStart + ((row + 0.5f) * Cell);
            for (var column = 0; column < Width; column++)
            {
                var x = XMin + ((column + 0.5f) * Cell);
                Height[(row * Width) + column] = VilleCpuGround.IsRoad(x, z) ? 0f : VilleLayout.SidewalkHeight;
            }
        }
    }

    private void FillLots()
    {
        for (var n = 0; n < Lots.Length; n++)
        {
            var lot = Lots[n];
            var near = VilleLayout.FacadeX * lot.Side;
            var far = (VilleLayout.FacadeX + lot.Depth) * lot.Side;
            FillBox(MathF.Min(near, far), MathF.Max(near, far), lot.ZMin, lot.ZMax, lot.Height, (short)n);
        }
    }

    /// <summary>Enseignes (à plat ou en drapeau, par leur boîte) et têtes de lampadaires : la pluie les frappe aussi.</summary>
    private void FillDetails(VilleLayout layout)
    {
        foreach (var sign in layout.Signs)
        {
            var half = sign.HalfExtents(0.25f);
            var center = sign.Across ? sign.Center : sign.Center + (sign.Normal * half.X);
            FillBox(center.X - half.X, center.X + half.X, center.Z - half.Z, center.Z + half.Z, center.Y + half.Y, -1);
        }

        foreach (var lamp in layout.Lamps)
        {
            FillBox(lamp.Head.X - 0.3f, lamp.Head.X + 0.3f, lamp.Head.Z - 0.15f, lamp.Head.Z + 0.15f, lamp.Head.Y, -1);
        }
    }

    private void FillBox(float xMin, float xMax, float zMin, float zMax, float height, short lot)
    {
        var columnStart = Math.Max(0, (int)MathF.Ceiling((xMin - XMin) / Cell));
        var columnEnd = Math.Min(Width, (int)MathF.Floor((xMax - XMin) / Cell));
        var rowStart = Math.Max(0, (int)MathF.Ceiling((zMin - VilleLayout.StreetStart) / Cell));
        var rowEnd = Math.Min(Rows, (int)MathF.Floor((zMax - VilleLayout.StreetStart) / Cell));
        for (var row = rowStart; row < rowEnd; row++)
        {
            for (var column = columnStart; column < columnEnd; column++)
            {
                var i = (row * Width) + column;
                Height[i] = MathF.Max(Height[i], height);
                if (lot >= 0)
                {
                    Lot[i] = lot;
                }
            }
        }
    }
}

/// <summary>
/// Charge de mesure : le vent dans la rue, fluide incompressible sur une grille décalée (vitesses sur les faces des cases). Un pas :
/// transport semi-lagrangien des vitesses, entraînement par le vent au-dessus des toits, puis pression par itérations de Jacobi et
/// projection, immeubles en obstacles. La rue forme un canyon : le vent qui passe au-dessus y fait tourner un tourbillon. Périodique
/// le long de la rue et en travers ; sol et plafond fermés. Rien de l'image n'en dépend.
/// </summary>
internal sealed class VilleCpuWind
{
    public const int Nx = 64;
    public const int Ny = 32;
    public const int Nz = 1152;
    public const int Cells = Nx * Ny * Nz;
    public const float Dx = 0.5f;
    public const float Dy = 1f;
    public const float Dz = 0.5f;
    public const float X0 = -16f;
    public const float Z0 = VilleLayout.StreetStart;

    /// <summary>Durée d'un pas du vent.</summary>
    public const float Step = 0.1f;

    /// <summary>Couches du haut entraînées vers le vent qui passe au-dessus de la ville.</summary>
    private const int DrivenLayers = 4;
    private const float DriveRate = 0.6f;

    private readonly Action<int> _advectLine;
    private readonly Action<int> _divergenceLine;
    private readonly Action<int> _jacobiLine;
    private readonly Action<int> _projectLine;
    private readonly ulong[] _lineSums = new ulong[Nz];
    private float[] _u = new float[Cells];
    private float[] _v = new float[Cells];
    private float[] _w = new float[Cells];
    private float[] _u2 = new float[Cells];
    private float[] _v2 = new float[Cells];
    private float[] _w2 = new float[Cells];
    private float[] _p = new float[Cells];
    private float[] _p2 = new float[Cells];
    private readonly float[] _divergence = new float[Cells];
    private readonly byte[] _solid = new byte[Cells];
    private int _firstLine;
    private float _driveX;
    private float _driveZ;

    public VilleCpuWind(VilleCpuCity city)
    {
        _advectLine = AdvectLine;
        _divergenceLine = DivergenceLine;
        _jacobiLine = JacobiLine;
        _projectLine = ProjectLine;
        for (var k = 0; k < Nz; k++)
        {
            for (var i = 0; i < Nx; i++)
            {
                var top = city.Height[city.IndexOf(X0 + ((i + 0.5f) * Dx), Z0 + ((k + 0.5f) * Dz))];
                for (var j = 0; j < Ny; j++)
                {
                    _solid[Index(i, j, k)] = (byte)((j + 0.5f) * Dy < top ? 1 : 0);
                }
            }
        }
    }

    /// <summary>Totaux de contrôle de la dernière passe, un par tranche de rue.</summary>
    public ulong[] LineSums => _lineSums;

    public static int Index(int i, int j, int k) => (((k * Ny) + j) * Nx) + i;

    /// <summary>Plus grande vitesse sur une face (m/s) : tests, pour voir que le calcul reste stable.</summary>
    public float MaxSpeed()
    {
        var most = 0f;
        for (var n = 0; n < Cells; n++)
        {
            most = MathF.Max(most, MathF.Max(MathF.Abs(_u[n]), MathF.Max(MathF.Abs(_v[n]), MathF.Abs(_w[n]))));
        }

        return most;
    }

    /// <summary>Vent à hauteur de goutte, case la plus proche (lecture rapide, sans interpolation).</summary>
    public Vector3 Near(float x, float y, float z)
    {
        var i = (int)MathF.Floor((x - X0) / Dx) & (Nx - 1);
        var j = Math.Clamp((int)(y / Dy), 0, Ny - 1);
        var k = (int)MathF.Floor((z - Z0) / Dz) % Nz;
        k = k < 0 ? k + Nz : k;
        var n = Index(i, j, k);
        return new Vector3(_u[n], _v[n], _w[n]);
    }

    /// <summary>Le vent qui passe au-dessus des toits, d'après le numéro du pas seul.</summary>
    public void SetDrive(long pass)
    {
        var t = pass * Step;
        _driveX = 3.2f + (1.6f * MathF.Sin(t * 0.21f)) + (0.7f * MathF.Sin(t * 0.83f));
        _driveZ = 1.1f * MathF.Sin(t * 0.13f);
    }

    /// <summary>Transport des vitesses, tranches de rue [<paramref name="first"/>, <paramref name="first"/> + <paramref name="count"/>).</summary>
    public long Advect(VilleCpuPool pool, int first, int count)
    {
        _firstLine = first;
        pool.Run(count, _advectLine);
        return (long)count * Nx * Ny;
    }

    /// <summary>Fin du transport : les nouvelles vitesses prennent la place des anciennes.</summary>
    public void EndAdvect()
    {
        (_u, _u2) = (_u2, _u);
        (_v, _v2) = (_v2, _v);
        (_w, _w2) = (_w2, _w);
    }

    /// <summary>Divergence des vitesses transportées, tranches [<paramref name="first"/>, <paramref name="first"/> + <paramref name="count"/>).</summary>
    public long Divergence(VilleCpuPool pool, int first, int count)
    {
        _firstLine = first;
        pool.Run(count, _divergenceLine);
        return (long)count * Nx * Ny;
    }

    /// <summary>Une partie d'une itération de Jacobi sur la pression, qui repart de la pression du pas précédent.</summary>
    public long Pressure(VilleCpuPool pool, int first, int count)
    {
        _firstLine = first;
        pool.Run(count, _jacobiLine);
        return (long)count * Nx * Ny;
    }

    /// <summary>Fin d'une itération : la nouvelle pression prend la place de l'ancienne.</summary>
    public void EndPressure() => (_p, _p2) = (_p2, _p);

    public long Project(VilleCpuPool pool, int first, int count)
    {
        _firstLine = first;
        pool.Run(count, _projectLine);
        return (long)count * Nx * Ny;
    }

    /// <summary>Lecture trilinéaire d'un champ dont les points sont en (X0 + (i + ox) Dx, (j + oy) Dy, Z0 + (k + oz) Dz).</summary>
    private static float Sample(float[] field, float ox, float oy, float oz, float x, float y, float z)
    {
        var fx = ((x - X0) / Dx) - ox;
        var fy = Math.Clamp((y / Dy) - oy, 0f, Ny - 1.001f);
        var fz = ((z - Z0) / Dz) - oz;
        var x0 = MathF.Floor(fx);
        var y0 = MathF.Floor(fy);
        var z0 = MathF.Floor(fz);
        var tx = fx - x0;
        var ty = fy - y0;
        var tz = fz - z0;
        var i0 = (int)x0 & (Nx - 1);
        var i1 = (i0 + 1) & (Nx - 1);
        var j0 = (int)y0;
        var k0 = (int)z0 % Nz;
        k0 = k0 < 0 ? k0 + Nz : k0;
        var k1 = k0 + 1 == Nz ? 0 : k0 + 1;
        var a = Index(0, j0, k0);
        var b = Index(0, j0, k1);
        var near = Lerp(Lerp(field[a + i0], field[a + i1], tx), Lerp(field[a + Nx + i0], field[a + Nx + i1], tx), ty);
        var far = Lerp(Lerp(field[b + i0], field[b + i1], tx), Lerp(field[b + Nx + i0], field[b + Nx + i1], tx), ty);
        return Lerp(near, far, tz);
    }

    private static float Lerp(float a, float b, float t) => a + ((b - a) * t);

    private bool OpenX(int i, int j, int k) => _solid[Index(i, j, k)] == 0 && _solid[Index((i + Nx - 1) & (Nx - 1), j, k)] == 0;

    private bool OpenY(int i, int j, int k) => j > 0 && _solid[Index(i, j, k)] == 0 && _solid[Index(i, j - 1, k)] == 0;

    private bool OpenZ(int i, int j, int k) => _solid[Index(i, j, k)] == 0 && _solid[Index(i, j, k == 0 ? Nz - 1 : k - 1)] == 0;

    private void AdvectLine(int line)
    {
        var k = _firstLine + line;
        var u = _u;
        var v = _v;
        var w = _w;
        var dt = Step;
        var sum = 0UL;
        for (var j = 0; j < Ny; j++)
        {
            var drive = j >= Ny - DrivenLayers ? DriveRate * dt : 0f;
            var y = (j + 0.5f) * Dy;
            for (var i = 0; i < Nx; i++)
            {
                var n = Index(i, j, k);
                var x = X0 + ((i + 0.5f) * Dx);
                var z = Z0 + ((k + 0.5f) * Dz);

                // Chaque composante est lue à sa face, remontée le long du vent, puis relue au point de départ.
                var nu = 0f;
                if (OpenX(i, j, k))
                {
                    var fx = x - (0.5f * Dx);
                    var bx = fx - (dt * u[n]);
                    var by = y - (dt * Sample(v, 0.5f, 0f, 0.5f, fx, y, z));
                    var bz = z - (dt * Sample(w, 0.5f, 0.5f, 0f, fx, y, z));
                    nu = Sample(u, 0f, 0.5f, 0.5f, bx, by, bz);
                    nu += (_driveX - nu) * drive;
                }

                var nv = 0f;
                if (OpenY(i, j, k))
                {
                    var fy = y - (0.5f * Dy);
                    var bx = x - (dt * Sample(u, 0f, 0.5f, 0.5f, x, fy, z));
                    var by = fy - (dt * v[n]);
                    var bz = z - (dt * Sample(w, 0.5f, 0.5f, 0f, x, fy, z));
                    nv = Sample(v, 0.5f, 0f, 0.5f, bx, by, bz) * (1f - drive);
                }

                var nw = 0f;
                if (OpenZ(i, j, k))
                {
                    var fz = z - (0.5f * Dz);
                    var bx = x - (dt * Sample(u, 0f, 0.5f, 0.5f, x, y, fz));
                    var by = y - (dt * Sample(v, 0.5f, 0f, 0.5f, x, y, fz));
                    var bz = fz - (dt * w[n]);
                    nw = Sample(w, 0.5f, 0.5f, 0f, bx, by, bz);
                    nw += (_driveZ - nw) * drive;
                }

                _u2[n] = nu;
                _v2[n] = nv;
                _w2[n] = nw;
                sum = VilleCpuNoise.Mix(sum, nu + nv + nw);
            }
        }

        _lineSums[k] = sum;
    }

    private void DivergenceLine(int line)
    {
        var k = _firstLine + line;
        var u = _u;
        var v = _v;
        var w = _w;
        var next = k + 1 == Nz ? 0 : k + 1;
        for (var j = 0; j < Ny; j++)
        {
            for (var i = 0; i < Nx; i++)
            {
                var n = Index(i, j, k);
                if (_solid[n] != 0)
                {
                    _divergence[n] = 0f;
                    continue;
                }

                var east = u[Index((i + 1) & (Nx - 1), j, k)];
                var top = j + 1 < Ny ? v[Index(i, j + 1, k)] : 0f;
                var far = w[Index(i, j, next)];
                _divergence[n] = ((east - u[n]) / Dx) + ((top - v[n]) / Dy) + ((far - w[n]) / Dz);
            }
        }
    }

    private void JacobiLine(int line)
    {
        var k = _firstLine + line;
        const float ax = 1f / (Dx * Dx);
        const float ay = 1f / (Dy * Dy);
        const float az = 1f / (Dz * Dz);
        var p = _p;
        var solid = _solid;
        var previous = k == 0 ? Nz - 1 : k - 1;
        var next = k + 1 == Nz ? 0 : k + 1;
        var sum = 0UL;
        for (var j = 0; j < Ny; j++)
        {
            for (var i = 0; i < Nx; i++)
            {
                var n = Index(i, j, k);
                if (solid[n] != 0)
                {
                    _p2[n] = 0f;
                    continue;
                }

                var total = 0f;
                var weight = 0f;
                var west = Index((i + Nx - 1) & (Nx - 1), j, k);
                var east = Index((i + 1) & (Nx - 1), j, k);
                var back = Index(i, j, previous);
                var front = Index(i, j, next);
                if (solid[west] == 0)
                {
                    total += ax * p[west];
                    weight += ax;
                }

                if (solid[east] == 0)
                {
                    total += ax * p[east];
                    weight += ax;
                }

                if (j > 0 && solid[n - Nx] == 0)
                {
                    total += ay * p[n - Nx];
                    weight += ay;
                }

                if (j + 1 < Ny && solid[n + Nx] == 0)
                {
                    total += ay * p[n + Nx];
                    weight += ay;
                }

                if (solid[back] == 0)
                {
                    total += az * p[back];
                    weight += az;
                }

                if (solid[front] == 0)
                {
                    total += az * p[front];
                    weight += az;
                }

                var value = weight > 0f ? (total - _divergence[n]) / weight : 0f;
                _p2[n] = value;
                sum = VilleCpuNoise.Mix(sum, value);
            }
        }

        _lineSums[k] = sum;
    }

    private void ProjectLine(int line)
    {
        var k = _firstLine + line;
        var p = _p;
        var previous = k == 0 ? Nz - 1 : k - 1;
        var sum = 0UL;
        for (var j = 0; j < Ny; j++)
        {
            for (var i = 0; i < Nx; i++)
            {
                var n = Index(i, j, k);
                var u = OpenX(i, j, k) ? _u[n] - ((p[n] - p[Index((i + Nx - 1) & (Nx - 1), j, k)]) / Dx) : 0f;
                var v = OpenY(i, j, k) ? _v[n] - ((p[n] - p[n - Nx]) / Dy) : 0f;
                var w = OpenZ(i, j, k) ? _w[n] - ((p[n] - p[Index(i, j, previous)]) / Dz) : 0f;
                _u[n] = u;
                _v[n] = v;
                _w[n] = w;
                sum = VilleCpuNoise.Mix(sum, u - w + v);
            }
        }

        _lineSums[k] = sum;
    }
}
