using Maus.Bench.Gpu.D3D11;
using Vortice.Direct3D12;
using Vortice.DXGI;

namespace Maus.Bench.Gpu.D3D12;

/// <summary>
/// Texture Direct3D 12 : ressource, état de chaque sous-ressource (niveau × face) pour les barrières, vues créées à la
/// demande dans les tas invisibles des shaders.
/// </summary>
internal sealed class D3D12Texture : ITexture
{
    private readonly D3D12GpuDevice _owner;
    private readonly Dictionary<int, CpuDescriptorHandle> _shaderViews = [];
    private readonly Dictionary<(int Mip, int Slice), CpuDescriptorHandle> _targets = [];
    private CpuDescriptorHandle? _depth;

    /// <param name="existing">Ressource déjà créée (image de la chaîne d'échange) : la texture prend possession de cette référence.</param>
    public D3D12Texture(D3D12GpuDevice owner, TextureDesc desc, ID3D12Resource? existing = null, ResourceStates initialState = ResourceStates.Common)
    {
        _owner = owner;
        Desc = desc;
        Resource = existing ?? Create(owner.Device, desc);
        States = new ResourceStates[desc.MipLevels * desc.Slices];
        Array.Fill(States, initialState);
    }

    public TextureDesc Desc { get; }

    public ID3D12Resource Resource { get; }

    public int Slices => Desc.Slices;

    /// <summary>État actuel de chaque sous-ressource (niveau + face × niveaux), tenu par la liste de commandes.</summary>
    public ResourceStates[] States { get; }

    public int Subresource(int mip, int slice) => mip + (slice * Desc.MipLevels);

    public CpuDescriptorHandle ShaderView(int mip)
    {
        if (_shaderViews.TryGetValue(mip, out var handle))
        {
            return handle;
        }

        var format = DxgiFormats.View(Desc.Format);
        var first = mip < 0 ? 0u : (uint)mip;
        var count = mip < 0 ? uint.MaxValue : 1u;
        var description = new ShaderResourceViewDescription
        {
            Format = format,
            Shader4ComponentMapping = ShaderComponentMapping.Default,
        };
        if (Desc.Kind == TextureKind.TextureCube)
        {
            description.ViewDimension = ShaderResourceViewDimension.TextureCube;
            description.TextureCube = new TextureCubeShaderResourceView { MostDetailedMip = first, MipLevels = count };
        }
        else if (Desc.Kind == TextureKind.Texture2DArray)
        {
            description.ViewDimension = ShaderResourceViewDimension.Texture2DArray;
            description.Texture2DArray = new Texture2DArrayShaderResourceView { MostDetailedMip = first, MipLevels = count, FirstArraySlice = 0, ArraySize = (uint)Slices };
        }
        else
        {
            description.ViewDimension = ShaderResourceViewDimension.Texture2D;
            description.Texture2D = new Texture2DShaderResourceView { MostDetailedMip = first, MipLevels = count };
        }

        handle = _owner.ShaderHeap.Allocate();
        _owner.Device.CreateShaderResourceView(Resource, description, handle);
        _shaderViews[mip] = handle;
        return handle;
    }

    public CpuDescriptorHandle TargetView(int mip, int slice)
    {
        if (_targets.TryGetValue((mip, slice), out var handle))
        {
            return handle;
        }

        var description = new RenderTargetViewDescription { Format = DxgiFormats.View(Desc.Format) };
        if (Desc.Kind == TextureKind.TextureCube)
        {
            description.ViewDimension = RenderTargetViewDimension.Texture2DArray;
            description.Texture2DArray = new Texture2DArrayRenderTargetView { MipSlice = (uint)mip, FirstArraySlice = (uint)slice, ArraySize = 1 };
        }
        else
        {
            description.ViewDimension = RenderTargetViewDimension.Texture2D;
            description.Texture2D = new Texture2DRenderTargetView { MipSlice = (uint)mip };
        }

        handle = _owner.TargetHeap.Allocate();
        _owner.Device.CreateRenderTargetView(Resource, description, handle);
        _targets[(mip, slice)] = handle;
        return handle;
    }

    public CpuDescriptorHandle DepthView()
    {
        if (_depth is { } existing)
        {
            return existing;
        }

        var handle = _owner.DepthHeap.Allocate();
        _owner.Device.CreateDepthStencilView(Resource, new DepthStencilViewDescription
        {
            Format = Format.D32_Float,
            ViewDimension = DepthStencilViewDimension.Texture2D,
            Texture2D = new Texture2DDepthStencilView { MipSlice = 0 },
        }, handle);
        _depth = handle;
        return handle;
    }

    public void Dispose()
    {
        _owner.Retire(Resource);
        foreach (var handle in _shaderViews.Values)
        {
            _owner.ShaderHeap.Free(handle);
        }

        foreach (var handle in _targets.Values)
        {
            _owner.TargetHeap.Free(handle);
        }

        if (_depth is { } depth)
        {
            _owner.DepthHeap.Free(depth);
        }
    }

    private static ID3D12Resource Create(ID3D12Device device, TextureDesc desc)
    {
        var flags = ResourceFlags.None;
        if (desc.Usage.HasFlag(TextureUsage.RenderTarget))
        {
            flags |= ResourceFlags.AllowRenderTarget;
        }

        if (desc.Usage.HasFlag(TextureUsage.DepthStencil))
        {
            flags |= ResourceFlags.AllowDepthStencil;
        }

        var format = DxgiFormats.Storage(desc.Format);
        var description = ResourceDescription.Texture2D(format, (uint)desc.Width, (uint)desc.Height, (ushort)desc.Slices, (ushort)desc.MipLevels, flags: flags);
        var resource = device.CreateCommittedResource(HeapType.Default, description, ResourceStates.Common);
        resource.Name = desc.Name;
        return resource;
    }
}

internal sealed class D3D12Buffer : IBuffer
{
    private readonly D3D12GpuDevice _owner;
    private readonly CpuDescriptorHandle? _shaderView;
    private readonly CpuDescriptorHandle? _storageView;

    public D3D12Buffer(D3D12GpuDevice owner, BufferDesc desc)
    {
        _owner = owner;
        Desc = desc;
        var flags = desc.Usage.HasFlag(BufferUsage.Storage) ? ResourceFlags.AllowUnorderedAccess : ResourceFlags.None;
        Resource = owner.Device.CreateCommittedResource(HeapType.Default, ResourceDescription.Buffer((ulong)desc.SizeInBytes, flags), ResourceStates.Common);
        Resource.Name = desc.Name;
        var elements = (uint)(desc.SizeInBytes / Math.Max(1, desc.Stride));
        if (desc.Usage.HasFlag(BufferUsage.Structured))
        {
            var handle = owner.ShaderHeap.Allocate();
            owner.Device.CreateShaderResourceView(Resource, new ShaderResourceViewDescription
            {
                Format = Format.Unknown,
                ViewDimension = ShaderResourceViewDimension.Buffer,
                Shader4ComponentMapping = ShaderComponentMapping.Default,
                Buffer = new BufferShaderResourceView
                {
                    FirstElement = 0,
                    NumElements = elements,
                    StructureByteStride = (uint)desc.Stride,
                    Flags = BufferShaderResourceViewFlags.None,
                },
            }, handle);
            _shaderView = handle;
        }

        if (desc.Usage.HasFlag(BufferUsage.Storage))
        {
            var handle = owner.ShaderHeap.Allocate();
            owner.Device.CreateUnorderedAccessView(Resource, null, new UnorderedAccessViewDescription
            {
                Format = Format.Unknown,
                ViewDimension = UnorderedAccessViewDimension.Buffer,
                Buffer = new BufferUnorderedAccessView
                {
                    FirstElement = 0,
                    NumElements = elements,
                    StructureByteStride = (uint)desc.Stride,
                    Flags = BufferUnorderedAccessViewFlags.None,
                },
            }, handle);
            _storageView = handle;
        }
    }

    public BufferDesc Desc { get; }

    public ID3D12Resource Resource { get; }

    /// <summary>État actuel, tenu par la liste de commandes.</summary>
    public ResourceStates State { get; set; } = ResourceStates.Common;

    public CpuDescriptorHandle ShaderView => _shaderView ?? throw new InvalidOperationException("Tampon non lisible : " + Desc.Name);

    public CpuDescriptorHandle StorageView => _storageView ?? throw new InvalidOperationException("Tampon non inscriptible : " + Desc.Name);

    public void Dispose()
    {
        _owner.Retire(Resource);
        if (_shaderView is { } srv)
        {
            _owner.ShaderHeap.Free(srv);
        }

        if (_storageView is { } uav)
        {
            _owner.ShaderHeap.Free(uav);
        }
    }
}

/// <summary>Pipeline de dessin. Le pilote le prépare parfois encore quand la scène le reçoit (<see cref="D3D12GpuDevice.Prepare"/>) : <see cref="State"/> l'attend.</summary>
internal sealed class D3D12Pipeline : IPipeline
{
    private readonly D3D12GpuDevice _owner;
    private readonly D3D12PipelineBuilds<ID3D12PipelineState>.Build _build;

    public D3D12Pipeline(D3D12GpuDevice owner, GraphicsPipelineDesc desc)
    {
        _owner = owner;
        Desc = desc;
        var description = new GraphicsPipelineStateDescription
        {
            RootSignature = owner.RootSignature,
            VertexShader = desc.VertexShader.Bytecode,
            PixelShader = desc.PixelShader?.Bytecode ?? ReadOnlyMemory<byte>.Empty,
            BlendState = Blend(desc.Blend),
            SampleMask = uint.MaxValue,
            RasterizerState = new RasterizerDescription(
                desc.Cull switch { CullMode.Back => Vortice.Direct3D12.CullMode.Back, CullMode.Front => Vortice.Direct3D12.CullMode.Front, _ => Vortice.Direct3D12.CullMode.None },
                FillMode.Solid,
                frontCounterClockwise: false,
                depthBias: desc.DepthBias,
                slopeScaledDepthBias: desc.SlopeScaledDepthBias,
                depthClipEnable: !desc.DepthClamp),
            DepthStencilState = new DepthStencilDescription(
                desc.Depth != DepthMode.None,
                desc.Depth == DepthMode.TestWrite ? DepthWriteMask.All : DepthWriteMask.Zero,
                desc.DepthGreater ? ComparisonFunction.GreaterEqual : ComparisonFunction.LessEqual),
            InputLayout = new InputLayoutDescription(desc.Layout.Select(e => new InputElementDescription(
                e.Semantic,
                (uint)e.SemanticIndex,
                DxgiFormats.ToDxgi(e.Format),
                (uint)e.Offset,
                (uint)e.Slot,
                e.PerInstance ? InputClassification.PerInstanceData : InputClassification.PerVertexData,
                e.PerInstance ? 1u : 0u)).ToArray()),
            PrimitiveTopologyType = PrimitiveTopologyType.Triangle,
            RenderTargetFormats = desc.RenderTargets.Select(DxgiFormats.ToDxgi).ToArray(),
            DepthStencilFormat = desc.DepthFormat == PixelFormat.Unknown ? Format.Unknown : Format.D32_Float,
            SampleDescription = new SampleDescription(1, 0),
        };
        _build = owner.Prepare(desc.Name, description.VertexShader.Length + description.PixelShader.Length, () => owner.Device.CreateGraphicsPipelineState(description));
    }

    public GraphicsPipelineDesc Desc { get; }

    public ID3D12PipelineState State => _build.Result;

    public void Dispose() => _build.Release(_owner.Retire);

    private static BlendDescription Blend(BlendMode mode)
    {
        var description = new BlendDescription { AlphaToCoverageEnable = false, IndependentBlendEnable = false };
        var target = mode switch
        {
            BlendMode.Additive => Enabled(Vortice.Direct3D12.Blend.One, Vortice.Direct3D12.Blend.One, Vortice.Direct3D12.Blend.One, Vortice.Direct3D12.Blend.One),
            BlendMode.AlphaBlend => Enabled(Vortice.Direct3D12.Blend.SourceAlpha, Vortice.Direct3D12.Blend.InverseSourceAlpha, Vortice.Direct3D12.Blend.One, Vortice.Direct3D12.Blend.InverseSourceAlpha),
            BlendMode.Premultiplied => Enabled(Vortice.Direct3D12.Blend.One, Vortice.Direct3D12.Blend.InverseSourceAlpha, Vortice.Direct3D12.Blend.One, Vortice.Direct3D12.Blend.InverseSourceAlpha),
            BlendMode.Multiply => Enabled(Vortice.Direct3D12.Blend.DestinationColor, Vortice.Direct3D12.Blend.Zero, Vortice.Direct3D12.Blend.DestinationAlpha, Vortice.Direct3D12.Blend.Zero),
            _ => new RenderTargetBlendDescription(false, false, Vortice.Direct3D12.Blend.One, Vortice.Direct3D12.Blend.Zero, BlendOperation.Add, Vortice.Direct3D12.Blend.One, Vortice.Direct3D12.Blend.Zero, BlendOperation.Add),
        };
        var span = description.RenderTarget.AsSpan();
        for (var i = 0; i < span.Length; i++)
        {
            span[i] = target;
        }

        return description;
    }

    private static RenderTargetBlendDescription Enabled(Vortice.Direct3D12.Blend source, Vortice.Direct3D12.Blend destination, Vortice.Direct3D12.Blend sourceAlpha, Vortice.Direct3D12.Blend destinationAlpha) =>
        new(true, false, source, destination, BlendOperation.Add, sourceAlpha, destinationAlpha, BlendOperation.Add);
}

/// <summary>Pipeline de calcul, préparé comme celui de dessin.</summary>
internal sealed class D3D12ComputePipeline : IComputePipeline
{
    private readonly D3D12GpuDevice _owner;
    private readonly D3D12PipelineBuilds<ID3D12PipelineState>.Build _build;

    public D3D12ComputePipeline(D3D12GpuDevice owner, ShaderCode code)
    {
        _owner = owner;
        Name = code.Name;
        var description = new ComputePipelineStateDescription { RootSignature = owner.RootSignature, ComputeShader = code.Bytecode };
        _build = owner.Prepare(code.Name, code.Bytecode.Length, () => owner.Device.CreateComputePipelineState(description));
    }

    public string Name { get; }

    public ID3D12PipelineState State => _build.Result;

    public void Dispose() => _build.Release(_owner.Retire);
}
