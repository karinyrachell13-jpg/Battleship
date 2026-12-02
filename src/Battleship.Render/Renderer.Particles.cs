using Silk.NET.Vulkan;
using Buffer = Silk.NET.Vulkan.Buffer;

namespace Battleship.Render;

/// <summary>GPU billboard particles: one instanced draw per effect shader, all sampling a Kenney sprite atlas.</summary>
public sealed unsafe partial class Renderer
{
    public const int ParticleFloats = 12;
    public const int ParticleKinds = 10;
    const int MaxParticles = 6000;
    // Alpha-blended kinds first (scorch, smoke, foam, water column), then additive light (haze, fire, spark, ember, ring, flash).
    static readonly int[] ParticleDrawOrder = [9, 1, 7, 8, 6, 0, 2, 5, 4, 3];

    Buffer[] pbuf = new Buffer[Frames]; DeviceMemory[] pmem = new DeviceMemory[Frames]; float*[] pptr = new float*[Frames];
    ShaderModule[] partModules = []; ShaderModule partVertex; Pipeline[] partPipes = [];
    DescriptorSet atlasSet; Image atlasImg; DeviceMemory atlasMem; ImageView atlasView; bool haveParticles;
    readonly int[] partCounts = new int[ParticleKinds]; float[] partData = new float[MaxParticles * ParticleFloats];

    void CreateParticleBuffers()
    {
        for (int i = 0; i < Frames; i++)
        {
            ulong size = (ulong)(MaxParticles * ParticleFloats * sizeof(float));
            CreateHostBuffer(size, BufferUsageFlags.StorageBufferBit, out pbuf[i], out pmem[i], out var p);
            pptr[i] = (float*)p;
            var db = new DescriptorBufferInfo(pbuf[i], 0, size);
            var w = new WriteDescriptorSet { SType = StructureType.WriteDescriptorSet, DstSet = sets[i], DstBinding = 4, DescriptorCount = 1, DescriptorType = DescriptorType.StorageBuffer, PBufferInfo = &db };
            vk.UpdateDescriptorSets(device, 1, &w, 0, null);
        }
    }

    /// <summary>Registers the particle shaders (vertex + one fragment per kind) and uploads the 4x4 sprite atlas.</summary>
    public void InitParticles(byte[] vertexSpirv, IReadOnlyList<byte[]> fragments, CpuImage atlas)
    {
        if (fragments.Count != ParticleKinds) throw new ArgumentException($"Expected {ParticleKinds} particle fragment shaders.");
        partVertex = MakeModule(vertexSpirv);
        partModules = new ShaderModule[ParticleKinds]; partPipes = new Pipeline[ParticleKinds];
        for (int i = 0; i < ParticleKinds; i++) { partModules[i] = MakeModule(fragments[i]); partPipes[i] = BuildPipeline(partModules[i], true, true, true, partVertex, noDepthWrite: true); }

        CreateTexture(atlas, false, out atlasImg, out atlasMem, out atlasView);
        var l = dslModel; var ai = new DescriptorSetAllocateInfo { SType = StructureType.DescriptorSetAllocateInfo, DescriptorPool = modelPool, DescriptorSetCount = 1, PSetLayouts = &l };
        Check(vk.AllocateDescriptorSets(device, &ai, out atlasSet), "vkAllocateDescriptorSets(atlas)");
        var db = new DescriptorBufferInfo(pbuf[0], 0, (ulong)(MaxParticles * ParticleFloats * sizeof(float)));
        var di = new DescriptorImageInfo(texSampler, atlasView, ImageLayout.ShaderReadOnlyOptimal);
        var wr = stackalloc WriteDescriptorSet[4];
        wr[0] = new WriteDescriptorSet { SType = StructureType.WriteDescriptorSet, DstSet = atlasSet, DstBinding = 0, DescriptorCount = 1, DescriptorType = DescriptorType.StorageBuffer, PBufferInfo = &db };
        for (uint i = 1; i < 4; i++)
            wr[i] = new WriteDescriptorSet { SType = StructureType.WriteDescriptorSet, DstSet = atlasSet, DstBinding = i, DescriptorCount = 1, DescriptorType = DescriptorType.CombinedImageSampler, PImageInfo = &di };
        vk.UpdateDescriptorSets(device, 4, wr, 0, null);
        haveParticles = true;
    }

    /// <summary>Particle floats grouped by kind (kind 0 first); counts[k] = number of particles of kind k. Copied during the next Draw.</summary>
    public void SetParticles(ReadOnlySpan<float> data, ReadOnlySpan<int> counts)
    {
        int n = Math.Min(data.Length / ParticleFloats, MaxParticles);
        data.Slice(0, n * ParticleFloats).CopyTo(partData);
        int left = n;
        for (int k = 0; k < ParticleKinds; k++) { partCounts[k] = k < counts.Length ? Math.Min(counts[k], left) : 0; left -= partCounts[k]; }
    }

    void UploadParticles()
    {
        int total = 0; foreach (var c in partCounts) total += c;
        if (total > 0) new Span<float>(partData, 0, total * ParticleFloats).CopyTo(new Span<float>(pptr[frame], total * ParticleFloats));
    }

    void RecordParticles(CommandBuffer cmd)
    {
        if (!haveParticles) return;
        var offs = stackalloc int[ParticleKinds]; int o = 0;
        for (int k = 0; k < ParticleKinds; k++) { offs[k] = o; o += partCounts[k]; }
        if (o == 0) return;
        var s2 = stackalloc DescriptorSet[2]; s2[0] = sets[frame]; s2[1] = atlasSet;
        vk.CmdBindDescriptorSets(cmd, PipelineBindPoint.Graphics, layout, 0, 2, s2, 0, null);
        foreach (int k in ParticleDrawOrder)
        {
            if (partCounts[k] == 0) continue;
            vk.CmdBindPipeline(cmd, PipelineBindPoint.Graphics, partPipes[k]);
            vk.CmdDraw(cmd, 6, (uint)partCounts[k], 0, (uint)offs[k]);
        }
    }

    DescriptorSet uiAtlasSet; Image uiImg; DeviceMemory uiImgMem; ImageView uiView; bool haveUiAtlas;

    /// <summary>Uploads the 2x2 ability-icon atlas the HUD shader samples (descriptor set 1).</summary>
    public void InitUiAtlas(CpuImage atlas)
    {
        CreateTexture(atlas, true, out uiImg, out uiImgMem, out uiView);
        var l = dslModel; var ai = new DescriptorSetAllocateInfo { SType = StructureType.DescriptorSetAllocateInfo, DescriptorPool = modelPool, DescriptorSetCount = 1, PSetLayouts = &l };
        Check(vk.AllocateDescriptorSets(device, &ai, out uiAtlasSet), "vkAllocateDescriptorSets(ui)");
        var db = new DescriptorBufferInfo(pbuf[0], 0, (ulong)(MaxParticles * ParticleFloats * sizeof(float)));
        var di = new DescriptorImageInfo(texSampler, uiView, ImageLayout.ShaderReadOnlyOptimal);
        var wr = stackalloc WriteDescriptorSet[4];
        wr[0] = new WriteDescriptorSet { SType = StructureType.WriteDescriptorSet, DstSet = uiAtlasSet, DstBinding = 0, DescriptorCount = 1, DescriptorType = DescriptorType.StorageBuffer, PBufferInfo = &db };
        for (uint i = 1; i < 4; i++)
            wr[i] = new WriteDescriptorSet { SType = StructureType.WriteDescriptorSet, DstSet = uiAtlasSet, DstBinding = i, DescriptorCount = 1, DescriptorType = DescriptorType.CombinedImageSampler, PImageInfo = &di };
        vk.UpdateDescriptorSets(device, 4, wr, 0, null);
        haveUiAtlas = true;
    }

    void BindUiAtlas(CommandBuffer cmd)
    {
        var s2 = stackalloc DescriptorSet[2]; s2[0] = sets[frame]; s2[1] = haveUiAtlas ? uiAtlasSet : atlasSet;
        vk.CmdBindDescriptorSets(cmd, PipelineBindPoint.Graphics, layout, 0, 2, s2, 0, null);
    }

    void DisposeParticles()
    {
        for (int i = 0; i < Frames; i++) if (pbuf[i].Handle != 0) { vk.UnmapMemory(device, pmem[i]); vk.DestroyBuffer(device, pbuf[i], null); vk.FreeMemory(device, pmem[i], null); }
        if (haveUiAtlas) { vk.DestroyImageView(device, uiView, null); vk.DestroyImage(device, uiImg, null); vk.FreeMemory(device, uiImgMem, null); }
        if (!haveParticles) return;
        foreach (var p in partPipes) vk.DestroyPipeline(device, p, null);
        foreach (var m in partModules) vk.DestroyShaderModule(device, m, null);
        vk.DestroyShaderModule(device, partVertex, null);
        vk.DestroyImageView(device, atlasView, null); vk.DestroyImage(device, atlasImg, null); vk.FreeMemory(device, atlasMem, null);
    }
}
