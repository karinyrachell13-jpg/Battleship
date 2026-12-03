using System.Runtime.InteropServices;
using Silk.NET.Vulkan;
using Buffer = Silk.NET.Vulkan.Buffer;

namespace Battleship.Render;

/// <summary>A model living on the GPU: vertex/index buffers plus albedo / normal / metal-rough textures bound in descriptor set 1.</summary>
public sealed class GpuModel
{
    /// <summary>Backend-private handle (the web renderer stores its JS-side model id here).</summary>
    public int Id = -1;
    internal Buffer VBuf, IBuf; internal DeviceMemory VMem, IMem;
    internal Image[] Img = new Image[3]; internal DeviceMemory[] ImgMem = new DeviceMemory[3]; internal ImageView[] Views = new ImageView[3];
    internal DescriptorSet Set; internal uint IndexCount;
    public ModelAsset Source { get; internal set; } = null!;
}

/// <summary>Draw call for <see cref="Renderer.Draw"/>: instances [First, First + Count) of the instance array use <see cref="Model"/>.</summary>
public readonly record struct ModelBatch(GpuModel Model, int FirstInstance, int InstanceCount);

public sealed unsafe partial class Renderer
{
    public const int InstanceFloats = 8;   // pos xyz, yaw, scale, flash, pitch, roll
    const int MaxInstances = 512;
    const int MaxModels = 32;

    ShaderModule pbrModule; Pipeline modelPipeline; DescriptorSetLayout dslModel; DescriptorPool modelPool; Sampler texSampler;
    Buffer[] instBuf = new Buffer[Frames]; DeviceMemory[] instMem = new DeviceMemory[Frames]; float*[] instPtr = new float*[Frames];
    readonly List<GpuModel> models = [];
    public int MaxTextureSize { get; set; } = 4096;

    bool anisotropy;
    bool HasModels => pbrModule.Handle != 0;

    void CreateModelLayouts()
    {
        var mb = stackalloc DescriptorSetLayoutBinding[4];
        mb[0] = new DescriptorSetLayoutBinding { Binding = 0, DescriptorType = DescriptorType.StorageBuffer, DescriptorCount = 1, StageFlags = ShaderStageFlags.VertexBit | ShaderStageFlags.FragmentBit };
        for (uint i = 1; i < 4; i++)
            mb[i] = new DescriptorSetLayoutBinding { Binding = i, DescriptorType = DescriptorType.CombinedImageSampler, DescriptorCount = 1, StageFlags = ShaderStageFlags.FragmentBit };
        var dli = new DescriptorSetLayoutCreateInfo { SType = StructureType.DescriptorSetLayoutCreateInfo, BindingCount = 4, PBindings = mb };
        Check(vk.CreateDescriptorSetLayout(device, &dli, null, out dslModel), "vkCreateDescriptorSetLayout(model)");

        var ps = stackalloc DescriptorPoolSize[2];
        ps[0] = new DescriptorPoolSize(DescriptorType.StorageBuffer, MaxModels + 10);
        ps[1] = new DescriptorPoolSize(DescriptorType.CombinedImageSampler, (MaxModels + 10) * 3);
        var dpi = new DescriptorPoolCreateInfo { SType = StructureType.DescriptorPoolCreateInfo, MaxSets = MaxModels + 10, PoolSizeCount = 2, PPoolSizes = ps };
        Check(vk.CreateDescriptorPool(device, &dpi, null, out modelPool), "vkCreateDescriptorPool(model)");

        vk.GetPhysicalDeviceFeatures(phys, out var feats);
        var sci = new SamplerCreateInfo
        {
            SType = StructureType.SamplerCreateInfo, MagFilter = Filter.Linear, MinFilter = Filter.Linear, MipmapMode = SamplerMipmapMode.Linear,
            AddressModeU = SamplerAddressMode.Repeat, AddressModeV = SamplerAddressMode.Repeat, AddressModeW = SamplerAddressMode.Repeat,
            AnisotropyEnable = anisotropy, MaxAnisotropy = anisotropy ? 8f : 1f, MinLod = 0, MaxLod = 16
        };
        Check(vk.CreateSampler(device, &sci, null, out texSampler), "vkCreateSampler");
    }

    void CreateInstanceBuffers()
    {
        for (int i = 0; i < Frames; i++)
        {
            ulong size = (ulong)(MaxInstances * InstanceFloats * sizeof(float));
            CreateHostBuffer(size, BufferUsageFlags.StorageBufferBit, out instBuf[i], out instMem[i], out var p);
            instPtr[i] = (float*)p;
            var db = new DescriptorBufferInfo(instBuf[i], 0, size);
            var w = new WriteDescriptorSet { SType = StructureType.WriteDescriptorSet, DstSet = sets[i], DstBinding = 3, DescriptorCount = 1, DescriptorType = DescriptorType.StorageBuffer, PBufferInfo = &db };
            vk.UpdateDescriptorSets(device, 1, &w, 0, null);
        }
    }

    void CreateHostBuffer(ulong size, BufferUsageFlags usage, out Buffer buf, out DeviceMemory mem, out void* mapped)
    {
        var bi = new BufferCreateInfo { SType = StructureType.BufferCreateInfo, Size = size, Usage = usage, SharingMode = SharingMode.Exclusive };
        Check(vk.CreateBuffer(device, &bi, null, out buf), "vkCreateBuffer");
        vk.GetBufferMemoryRequirements(device, buf, out var req);
        var mai = new MemoryAllocateInfo { SType = StructureType.MemoryAllocateInfo, AllocationSize = req.Size, MemoryTypeIndex = FindMem(req.MemoryTypeBits, MemoryPropertyFlags.HostVisibleBit | MemoryPropertyFlags.HostCoherentBit) };
        Check(vk.AllocateMemory(device, &mai, null, out mem), "vkAllocateMemory");
        vk.BindBufferMemory(device, buf, mem, 0);
        void* m; Check(vk.MapMemory(device, mem, 0, size, 0, &m), "vkMapMemory"); mapped = m;
    }

    CommandBuffer BeginOneShot()
    {
        var ai = new CommandBufferAllocateInfo { SType = StructureType.CommandBufferAllocateInfo, CommandPool = cmdPool, Level = CommandBufferLevel.Primary, CommandBufferCount = 1 };
        vk.AllocateCommandBuffers(device, &ai, out var cb);
        var bi = new CommandBufferBeginInfo { SType = StructureType.CommandBufferBeginInfo, Flags = CommandBufferUsageFlags.OneTimeSubmitBit };
        vk.BeginCommandBuffer(cb, &bi);
        return cb;
    }

    void EndOneShot(CommandBuffer cb)
    {
        vk.EndCommandBuffer(cb);
        var si = new SubmitInfo { SType = StructureType.SubmitInfo, CommandBufferCount = 1, PCommandBuffers = &cb };
        Check(vk.QueueSubmit(queue, 1, &si, default), "vkQueueSubmit(oneshot)");
        vk.QueueWaitIdle(queue);
        vk.FreeCommandBuffers(device, cmdPool, 1, &cb);
    }

    static CpuImage Downscale(CpuImage src, int max)
    {
        var cur = src;
        while (cur.Width > max || cur.Height > max)
        {
            int nw = Math.Max(1, cur.Width / 2), nh = Math.Max(1, cur.Height / 2);
            var d = new byte[nw * nh * 4];
            for (int y = 0; y < nh; y++)
                for (int x = 0; x < nw; x++)
                    for (int c = 0; c < 4; c++)
                    {
                        int x0 = Math.Min(x * 2, cur.Width - 1), x1 = Math.Min(x * 2 + 1, cur.Width - 1), y0 = Math.Min(y * 2, cur.Height - 1), y1 = Math.Min(y * 2 + 1, cur.Height - 1);
                        int s = cur.Rgba[(y0 * cur.Width + x0) * 4 + c] + cur.Rgba[(y0 * cur.Width + x1) * 4 + c] + cur.Rgba[(y1 * cur.Width + x0) * 4 + c] + cur.Rgba[(y1 * cur.Width + x1) * 4 + c];
                        d[(y * nw + x) * 4 + c] = (byte)((s + 2) >> 2);
                    }
            cur = new CpuImage(nw, nh, d);
        }
        return cur;
    }

    void CreateTexture(CpuImage cpu, bool srgb, out Image image, out DeviceMemory memory, out ImageView view)
    {
        cpu = Downscale(cpu, MaxTextureSize);
        uint w = (uint)cpu.Width, h = (uint)cpu.Height;
        uint mips = (uint)Math.Floor(Math.Log2(Math.Max(w, h))) + 1;
        var fmt = srgb ? Format.R8G8B8A8Srgb : Format.R8G8B8A8Unorm;

        CreateHostBuffer((ulong)cpu.Rgba.Length, BufferUsageFlags.TransferSrcBit, out var staging, out var stagingMem, out var sp);
        cpu.Rgba.AsSpan().CopyTo(new Span<byte>(sp, cpu.Rgba.Length));

        var ii = new ImageCreateInfo
        {
            SType = StructureType.ImageCreateInfo, ImageType = ImageType.Type2D, Format = fmt, Extent = new Extent3D(w, h, 1), MipLevels = mips, ArrayLayers = 1,
            Samples = SampleCountFlags.Count1Bit, Tiling = ImageTiling.Optimal, Usage = ImageUsageFlags.TransferSrcBit | ImageUsageFlags.TransferDstBit | ImageUsageFlags.SampledBit, SharingMode = SharingMode.Exclusive
        };
        Check(vk.CreateImage(device, &ii, null, out image), "vkCreateImage(tex)");
        vk.GetImageMemoryRequirements(device, image, out var req);
        var mai = new MemoryAllocateInfo { SType = StructureType.MemoryAllocateInfo, AllocationSize = req.Size, MemoryTypeIndex = FindMem(req.MemoryTypeBits, MemoryPropertyFlags.DeviceLocalBit) };
        Check(vk.AllocateMemory(device, &mai, null, out memory), "vkAllocateMemory(tex)");
        vk.BindImageMemory(device, image, memory, 0);

        var cb = BeginOneShot();
        Barrier(cb, image, 0, mips, ImageLayout.Undefined, ImageLayout.TransferDstOptimal, 0, AccessFlags.TransferWriteBit, PipelineStageFlags.TopOfPipeBit, PipelineStageFlags.TransferBit);
        var region = new BufferImageCopy { ImageSubresource = new ImageSubresourceLayers(ImageAspectFlags.ColorBit, 0, 0, 1), ImageExtent = new Extent3D(w, h, 1) };
        vk.CmdCopyBufferToImage(cb, staging, image, ImageLayout.TransferDstOptimal, 1, &region);

        int mw = (int)w, mh = (int)h;
        for (uint i = 1; i < mips; i++)
        {
            Barrier(cb, image, i - 1, 1, ImageLayout.TransferDstOptimal, ImageLayout.TransferSrcOptimal, AccessFlags.TransferWriteBit, AccessFlags.TransferReadBit, PipelineStageFlags.TransferBit, PipelineStageFlags.TransferBit);
            int nw = Math.Max(1, mw / 2), nh = Math.Max(1, mh / 2);
            var blit = new ImageBlit
            {
                SrcSubresource = new ImageSubresourceLayers(ImageAspectFlags.ColorBit, i - 1, 0, 1),
                DstSubresource = new ImageSubresourceLayers(ImageAspectFlags.ColorBit, i, 0, 1)
            };
            blit.SrcOffsets[1] = new Offset3D(mw, mh, 1); blit.DstOffsets[1] = new Offset3D(nw, nh, 1);
            vk.CmdBlitImage(cb, image, ImageLayout.TransferSrcOptimal, image, ImageLayout.TransferDstOptimal, 1, &blit, Filter.Linear);
            Barrier(cb, image, i - 1, 1, ImageLayout.TransferSrcOptimal, ImageLayout.ShaderReadOnlyOptimal, AccessFlags.TransferReadBit, AccessFlags.ShaderReadBit, PipelineStageFlags.TransferBit, PipelineStageFlags.FragmentShaderBit);
            mw = nw; mh = nh;
        }
        Barrier(cb, image, mips - 1, 1, ImageLayout.TransferDstOptimal, ImageLayout.ShaderReadOnlyOptimal, AccessFlags.TransferWriteBit, AccessFlags.ShaderReadBit, PipelineStageFlags.TransferBit, PipelineStageFlags.FragmentShaderBit);
        EndOneShot(cb);
        vk.UnmapMemory(device, stagingMem); vk.DestroyBuffer(device, staging, null); vk.FreeMemory(device, stagingMem, null);

        var vi = new ImageViewCreateInfo { SType = StructureType.ImageViewCreateInfo, Image = image, ViewType = ImageViewType.Type2D, Format = fmt, SubresourceRange = new ImageSubresourceRange(ImageAspectFlags.ColorBit, 0, mips, 0, 1) };
        Check(vk.CreateImageView(device, &vi, null, out view), "vkCreateImageView(tex)");
    }

    void Barrier(CommandBuffer cb, Image img, uint baseMip, uint mipCount, ImageLayout from, ImageLayout to, AccessFlags src, AccessFlags dst, PipelineStageFlags srcStage, PipelineStageFlags dstStage)
    {
        var b = new ImageMemoryBarrier
        {
            SType = StructureType.ImageMemoryBarrier, OldLayout = from, NewLayout = to, SrcQueueFamilyIndex = Vk.QueueFamilyIgnored, DstQueueFamilyIndex = Vk.QueueFamilyIgnored,
            Image = img, SrcAccessMask = src, DstAccessMask = dst, SubresourceRange = new ImageSubresourceRange(ImageAspectFlags.ColorBit, baseMip, mipCount, 0, 1)
        };
        vk.CmdPipelineBarrier(cb, srcStage, dstStage, 0, 0, null, 0, null, 1, &b);
    }

    /// <summary>Uploads a model (geometry + PBR textures) to the GPU. Call after construction; a few dozen models fit.</summary>
    public GpuModel UploadModel(ModelAsset a)
    {
        if (!HasModels) throw new InvalidOperationException("Renderer was created without the PBR shader module.");
        if (models.Count >= MaxModels) throw new InvalidOperationException("Too many models.");
        var m = new GpuModel { Source = a, IndexCount = (uint)a.Indices.Length };

        ulong vsize = (ulong)(a.Vertices.Length * sizeof(float)), isize = (ulong)(a.Indices.Length * sizeof(uint));
        CreateHostBuffer(vsize, BufferUsageFlags.StorageBufferBit, out m.VBuf, out m.VMem, out var vp);
        a.Vertices.AsSpan().CopyTo(new Span<float>(vp, a.Vertices.Length)); vk.UnmapMemory(device, m.VMem);
        CreateHostBuffer(isize, BufferUsageFlags.IndexBufferBit, out m.IBuf, out m.IMem, out var ip);
        a.Indices.AsSpan().CopyTo(new Span<uint>(ip, a.Indices.Length)); vk.UnmapMemory(device, m.IMem);

        CreateTexture(a.Albedo, true, out m.Img[0], out m.ImgMem[0], out m.Views[0]);
        CreateTexture(a.Normal, false, out m.Img[1], out m.ImgMem[1], out m.Views[1]);
        CreateTexture(a.MetalRough, false, out m.Img[2], out m.ImgMem[2], out m.Views[2]);

        var l = dslModel; var ai = new DescriptorSetAllocateInfo { SType = StructureType.DescriptorSetAllocateInfo, DescriptorPool = modelPool, DescriptorSetCount = 1, PSetLayouts = &l };
        Check(vk.AllocateDescriptorSets(device, &ai, out m.Set), "vkAllocateDescriptorSets(model)");
        var db = new DescriptorBufferInfo(m.VBuf, 0, vsize);
        var di = stackalloc DescriptorImageInfo[3];
        for (int i = 0; i < 3; i++) di[i] = new DescriptorImageInfo(texSampler, m.Views[i], ImageLayout.ShaderReadOnlyOptimal);
        var wr = stackalloc WriteDescriptorSet[4];
        wr[0] = new WriteDescriptorSet { SType = StructureType.WriteDescriptorSet, DstSet = m.Set, DstBinding = 0, DescriptorCount = 1, DescriptorType = DescriptorType.StorageBuffer, PBufferInfo = &db };
        for (uint i = 0; i < 3; i++)
            wr[i + 1] = new WriteDescriptorSet { SType = StructureType.WriteDescriptorSet, DstSet = m.Set, DstBinding = i + 1, DescriptorCount = 1, DescriptorType = DescriptorType.CombinedImageSampler, PImageInfo = &di[i] };
        vk.UpdateDescriptorSets(device, 4, wr, 0, null);
        models.Add(m);
        return m;
    }

    void RecordModels(CommandBuffer cmd, ReadOnlySpan<ModelBatch> batches)
    {
        if (!HasModels || batches.Length == 0) return;
        vk.CmdBindPipeline(cmd, PipelineBindPoint.Graphics, modelPipeline);
        var set0 = sets[frame];
        foreach (var b in batches)
        {
            if (b.InstanceCount <= 0) continue;
            var sets2 = stackalloc DescriptorSet[2]; sets2[0] = set0; sets2[1] = b.Model.Set;
            vk.CmdBindDescriptorSets(cmd, PipelineBindPoint.Graphics, layout, 0, 2, sets2, 0, null);
            vk.CmdBindIndexBuffer(cmd, b.Model.IBuf, 0, IndexType.Uint32);
            vk.CmdDrawIndexed(cmd, b.Model.IndexCount, (uint)b.InstanceCount, 0, 0, (uint)b.FirstInstance);
        }
    }

    void DisposeModels()
    {
        if (!HasModels) return;
        foreach (var m in models)
        {
            vk.DestroyBuffer(device, m.VBuf, null); vk.FreeMemory(device, m.VMem, null);
            vk.DestroyBuffer(device, m.IBuf, null); vk.FreeMemory(device, m.IMem, null);
            for (int i = 0; i < 3; i++) { vk.DestroyImageView(device, m.Views[i], null); vk.DestroyImage(device, m.Img[i], null); vk.FreeMemory(device, m.ImgMem[i], null); }
        }
        for (int i = 0; i < Frames; i++) { vk.UnmapMemory(device, instMem[i]); vk.DestroyBuffer(device, instBuf[i], null); vk.FreeMemory(device, instMem[i], null); }
        vk.DestroySampler(device, texSampler, null); vk.DestroyDescriptorPool(device, modelPool, null);
        vk.DestroyPipeline(device, modelPipeline, null); vk.DestroyDescriptorSetLayout(device, dslModel, null); vk.DestroyShaderModule(device, pbrModule, null);
    }
}
