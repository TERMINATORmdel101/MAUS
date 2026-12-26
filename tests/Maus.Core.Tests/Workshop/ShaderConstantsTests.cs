using System.Reflection;
using System.Runtime.InteropServices;
using Maus.Bench.Gpu;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11.Shader;

namespace Maus.Core.Tests.Workshop;

/// <summary>
/// Ce que le C# envoie à la carte est ce que les shaders lisent : mêmes champs, mêmes places, même taille. Un champ ajouté d'un seul côté,
/// ou deux champs échangés, ne donne aucune erreur : la scène se dessine avec de faux nombres. Lu dans les shaders déjà compilés, sans
/// carte graphique.
/// <para>
/// Non couverts : la galerie des glaces, pour ses propres tampons (ses shaders sont livrés sans cette description ; ses constantes sont
/// celles de common.hlsli, vérifiées ici), et les tampons de simples nombres, qui n'ont pas de champs.
/// </para>
/// </summary>
public sealed class ShaderConstantsTests
{
    /// <summary>
    /// Les structures qui n'ont pas le même nom des deux côtés : celui du shader, puis celui du C#. <c>null</c> : aucune structure C# à comparer.
    /// </summary>
    private static readonly Dictionary<string, string?> OtherNames = new(StringComparer.Ordinal)
    {
        ["Rock"] = "RockInstance",
        ["Stone"] = "StoneInstance",
        ["VilleLight"] = "VilleLightData",
        ["CarLamp"] = "VilleCarLamp",
        ["ReflectedLamp"] = "VilleCarLamp",
        ["SignInfo"] = "VilleSignGpu",
        ["HaloInfo"] = "VilleSignHalo",
        ["Plume"] = "AirPlume",
        ["Grain"] = "DesertGrain",

        // Écrites et relues par la carte seule.
        ["Drop"] = null,
        ["Particle"] = null,

        // Envoyées en Vector4, sans structure ; et CarBeam est VilleCarLamp, où un nombre a un autre sens.
        ["UiConstants"] = null,
        ["RainAlleyLight"] = null,
        ["CarBeam"] = null,
    };

    [Fact]
    public void The_structures_sent_to_the_card_are_the_ones_the_shaders_read()
    {
        var shaders = new ShaderLibrary();
        var types = typeof(ShaderLibrary).Assembly.GetTypes().ToLookup(t => t.Name, StringComparer.Ordinal);
        var compared = new HashSet<string>(StringComparer.Ordinal);

        // Chaque écart une seule fois, avec le premier shader qui le montre : la structure commune est lue par presque tous.
        var differences = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var shader in ShaderManifest.All)
        {
            using var description = Compiler.Reflect<ID3D11ShaderReflection>(shaders.Get(shader.File, shader.Entry, shader.Profile, shader.Defines).Bytecode.Span);
            foreach (var buffer in description.ConstantBuffers)
            {
                var (name, fields) = Structure(buffer);
                if (fields.Count == 0 || OtherNames.GetValueOrDefault(name, name) is not { } twin)
                {
                    continue;
                }

                // Un même nom peut servir à plusieurs scènes (FilmConstants) : chacune envoie la sienne au même shader.
                compared.Add(name);
                var size = (int)buffer.Description.Size;
                foreach (var type in types[twin].Where(type => !Matches(type, size, fields)))
                {
                    var difference = $"{Text(size, fields)}\n  {type.FullName} : {Text(Marshal.SizeOf(type), Fields(type))}";
                    differences.TryAdd(difference, $"{name} de {shader.File} : {difference}");
                }

                if (!types.Contains(twin))
                {
                    differences.TryAdd(name, $"{name} de {shader.File} : aucune structure C# de ce nom. Si elle s'appelle autrement, l'ajouter à OtherNames.");
                }
            }
        }

        Assert.True(compared.Count >= 10, $"Seulement {compared.Count} structures lues dans les shaders : cet essai ne vérifie plus rien.");
        Assert.True(differences.Count == 0,
            "Le C# n'envoie pas ce que le shader lit (place de chaque champ, en octets). Les deux se corrigent ensemble :\n" + string.Join("\n", differences.Values));
    }

    /// <summary>Le nom d'une structure et la place de chaque champ, d'après le shader compilé ; aucun champ pour un tampon de simples nombres.</summary>
    private static (string Name, IReadOnlyDictionary<int, string> Fields) Structure(ID3D11ShaderReflectionConstantBuffer buffer)
    {
        if (buffer.Description.Type == ConstantBufferType.ConstantBuffer)
        {
            return (buffer.Description.Name, buffer.Variables.ToDictionary(v => (int)v.Description.StartOffset, v => v.Description.Name));
        }

        var element = buffer.Variables[0].VariableType;
        var members = Enumerable.Range(0, (int)element.Description.MemberCount).Select(i => (uint)i);
        return (element.Description.Name, members.ToDictionary(i => (int)element.GetMemberTypeByIndex(i).Description.Offset, element.GetMemberTypeName));
    }

    /// <summary>La place de chaque champ d'une structure C#. Celui d'une propriété s'appelle « &lt;Nom&gt;k__BackingField ».</summary>
    private static Dictionary<int, string> Fields(Type type) =>
        type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .ToDictionary(f => (int)Marshal.OffsetOf(type, f.Name), f => f.Name.TrimStart('<').Split('>')[0]);

    /// <summary>
    /// Même taille, et à la place de chaque champ du shader un champ C# du même nom. Le C# peut l'écrire plus long : « LightPositions » pour
    /// un tableau « LightPosition », ou « Text0 » à « Text3 » pour les quatre nombres de « Text ».
    /// </summary>
    private static bool Matches(Type type, int size, IReadOnlyDictionary<int, string> fields)
    {
        var sent = Fields(type);
        return Marshal.SizeOf(type) == size && fields.All(f => sent.TryGetValue(f.Key, out var name) && name.StartsWith(f.Value, StringComparison.Ordinal));
    }

    private static string Text(int size, IReadOnlyDictionary<int, string> fields) =>
        string.Join(", ", fields.OrderBy(f => f.Key).Select(f => $"{f.Value} {f.Key}")) + $" ; {size} octets";
}
