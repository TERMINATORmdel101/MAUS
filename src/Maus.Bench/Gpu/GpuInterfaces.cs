using System.Numerics;

namespace Maus.Bench.Gpu;

public interface ITexture : IDisposable
{
    TextureDesc Desc { get; }
}

public interface IBuffer : IDisposable
{
    BufferDesc Desc { get; }
}

public interface IPipeline : IDisposable
{
    GraphicsPipelineDesc Desc { get; }
}

public interface IComputePipeline : IDisposable
{
    string Name { get; }
}

/// <summary>Structure d'accélération du lancer de rayons (un maillage, ou la scène entière), construite par la carte.</summary>
public interface IAccelerationStructure : IDisposable
{
    string Name { get; }
}

/// <summary>Une partie d'un maillage de lancer de rayons (une matière) : sommets et indices dans les tampons communs.</summary>
public readonly record struct MeshRange(int FirstVertex, int VertexCount, int FirstIndex, int IndexCount);

/// <summary>Un maillage placé dans la scène du lancer de rayons.</summary>
/// <param name="Mesh">Structure du maillage.</param>
/// <param name="Transform">Placement (matrice en lignes, comme le reste du moteur : position = sommet × matrice).</param>
/// <param name="Id">Numéro rendu au shader (InstanceID, 24 bits) : ici, la ligne du tableau des matières.</param>
/// <param name="Mask">Masque de 8 bits : un rayon ne voit que les instances dont le masque croise le sien.</param>
public readonly record struct RayInstance(IAccelerationStructure Mesh, Matrix4x4 Transform, int Id, byte Mask);

/// <summary>
/// Lancer de rayons matériel : DirectX Raytracing 1.1, avec des requêtes de rayons directement dans les shaders (modèle
/// 6.5). Direct3D 12 seulement, sur les cartes et pilotes qui le gèrent.
/// </summary>
public interface IRayTracing
{
    /// <summary>
    /// Construit la structure d'un maillage de triangles opaques en une ou plusieurs parties (pendant le chargement, dans
    /// une image) : les positions sont les trois premiers flottants de chaque sommet ; les indices (32 bits) de chaque
    /// partie comptent à partir de son premier sommet. Le shader reconnaît la partie touchée (GeometryIndex).
    /// </summary>
    IAccelerationStructure BuildMesh(IBuffer vertices, int stride, IBuffer indices, ReadOnlySpan<MeshRange> parts, string name);

    /// <summary>Construit la structure de la scène à partir des maillages placés (pendant le chargement, dans une image).</summary>
    IAccelerationStructure BuildScene(ReadOnlySpan<RayInstance> instances, string name);

    /// <summary>Donne la scène aux shaders, au registre t<paramref name="slot"/> (RaytracingAccelerationStructure).</summary>
    void Bind(int slot, IAccelerationStructure? scene);
}

/// <summary>
/// Carte graphique et sa fenêtre : création des ressources, enregistrement des commandes, présentation.
/// Une seule liste de commandes (comme le contexte immédiat de Direct3D 11) ; le moteur Direct3D 12 gère lui-même
/// les barrières de ressources, les descripteurs et les images en vol, pour que les scènes soient identiques.
/// </summary>
public interface IGpuDevice : IDisposable
{
    GpuApi Api { get; }

    string AdapterName { get; }

    /// <summary>Version du pilote de cette carte, lue à la création, avant toute mesure ; <c>null</c> si elle n'a pas pu être lue.</summary>
    string? DriverVersion { get; }

    /// <summary>Mémoire vidéo dédiée annoncée par la carte (octets).</summary>
    long DedicatedVideoMemory { get; }

    /// <summary>Taille de l'image affichée (la fenêtre, ou l'image hors écran des captures).</summary>
    int OutputWidth { get; }

    int OutputHeight { get; }

    /// <summary>Image de la fenêtre à dessiner pour l'image en cours (change à chaque présentation).</summary>
    ITexture BackBuffer { get; }

    ICommandList Commands { get; }

    /// <summary>Durée de la dernière image mesurée par la carte elle-même (horodatages), avec quelques images de retard.</summary>
    double LastGpuFrameMilliseconds { get; }

    /// <summary>Lancer de rayons matériel (DXR 1.1) ; <c>null</c> avec Direct3D 11 ou sur une carte qui ne le gère pas.</summary>
    IRayTracing? RayTracing { get; }

    ITexture CreateTexture(TextureDesc desc);

    /// <summary>
    /// Remplit un niveau de détail d'une texture depuis la mémoire du processeur (chargement, hors mesure). <paramref name="slice"/> : numéro
    /// de l'image dans un tableau.
    /// </summary>
    void UploadTexture(ITexture texture, int mip, ReadOnlySpan<byte> data, int rowPitch, int slice = 0);

    IBuffer CreateBuffer(BufferDesc desc, ReadOnlySpan<byte> initialData = default);

    /// <summary>
    /// Pipeline de dessin. Demandé pendant une image (le chargement d'une scène), Direct3D 12 le prépare à côté : s'il est refusé, l'erreur sort
    /// de <see cref="WaitIdle"/>, avec son nom.
    /// </summary>
    IPipeline CreatePipeline(GraphicsPipelineDesc desc);

    /// <summary>Pipeline de calcul, préparé comme <see cref="CreatePipeline"/>.</summary>
    IComputePipeline CreateComputePipeline(ShaderCode computeShader);

    /// <summary>Début d'une image : à appeler avant d'enregistrer des commandes.</summary>
    void BeginFrame();

    /// <summary>Fin d'une image : soumet les commandes et affiche l'image (sans attendre la synchronisation verticale).</summary>
    void Present();

    /// <summary>
    /// Attend que la carte ait terminé tout le travail soumis (fin d'un chargement, d'une mesure, capture), et que chaque pipeline demandé soit
    /// prêt : aucun ne se prépare pendant une mesure.
    /// </summary>
    void WaitIdle();

    /// <summary>Copie l'image affichée en mémoire (RVBA 8 bits par composante) : captures de contrôle.</summary>
    byte[] CaptureBackBuffer(out int width, out int height)
    {
        width = OutputWidth;
        height = OutputHeight;
        return ReadTexture(BackBuffer);
    }

    /// <summary>
    /// Copie en mémoire le premier niveau d'une texture 2D RVBA 8 bits (vignettes des scènes, image du résultat). Attend
    /// que la carte ait fini : à n'appeler qu'en dehors des mesures.
    /// </summary>
    byte[] ReadTexture(ITexture texture);
}

/// <summary>Commandes de rendu, dans l'ordre où la carte les exécutera.</summary>
public interface ICommandList
{
    void SetRenderTargets(ReadOnlySpan<ITexture> colors, ITexture? depth, int mip = 0, int slice = 0);

    void SetRenderTarget(ITexture? color, ITexture? depth = null, int mip = 0, int slice = 0)
    {
        if (color is null)
        {
            SetRenderTargets([], depth, mip, slice);
        }
        else
        {
            SetRenderTargets([color], depth, mip, slice);
        }
    }

    void SetViewport(float x, float y, float width, float height);

    /// <summary>Rectangle de découpe (toujours actif) : à appeler après chaque changement de cible.</summary>
    void SetScissor(int left, int top, int right, int bottom);

    void Clear(ITexture target, ColorF color, int mip = 0, int slice = 0);

    void ClearDepth(ITexture depth, float value);

    void SetPipeline(IPipeline pipeline);

    void SetComputePipeline(IComputePipeline pipeline);

    /// <summary>Constantes du registre b<paramref name="slot"/> (0 ou 1), au plus 4 096 octets.</summary>
    void SetConstants<T>(int slot, in T data)
        where T : unmanaged;

    /// <summary>Texture lue par les shaders (registre t<paramref name="slot"/>, 0 à 15) ; <paramref name="mip"/> = -1 pour tous les niveaux.</summary>
    void SetTexture(int slot, ITexture? texture, int mip = -1);

    /// <summary>Tampon lu par les shaders (registre t<paramref name="slot"/>).</summary>
    void SetBuffer(int slot, IBuffer? buffer);

    /// <summary>Tampon écrit par un shader de calcul (registre u<paramref name="slot"/>, 0 à 7).</summary>
    void SetStorageBuffer(int slot, IBuffer? buffer);

    void SetVertexBuffer(int slot, IBuffer? buffer, int stride);

    /// <summary>Sommets valables pour cette image seulement (interface, textes) : copiés dans un tampon tournant.</summary>
    void SetTransientVertices<T>(int slot, ReadOnlySpan<T> vertices)
        where T : unmanaged;

    void SetIndexBuffer(IBuffer? buffer);

    void Draw(int vertexCount, int instanceCount = 1, int firstVertex = 0, int firstInstance = 0);

    void DrawIndexed(int indexCount, int instanceCount = 1, int firstIndex = 0, int baseVertex = 0, int firstInstance = 0);

    void Dispatch(int groupsX, int groupsY, int groupsZ);

    /// <summary>Remplace une partie d'un tampon (données venues du processeur).</summary>
    void UpdateBuffer<T>(IBuffer buffer, ReadOnlySpan<T> data, int offsetBytes = 0)
        where T : unmanaged;

    /// <summary>Copie une texture entière dans une autre de même taille et de même format.</summary>
    void CopyTexture(ITexture destination, ITexture source);

    /// <summary>
    /// Envoie à la carte le travail déjà enregistré. Les scènes très lourdes découpent l'image en bandes et envoient
    /// chaque bande séparément : aucune commande ne dure assez longtemps pour que Windows croie la carte bloquée.
    /// </summary>
    void Flush();
}
