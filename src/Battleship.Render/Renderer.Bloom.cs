using Silk.NET.Core.Native;
using Silk.NET.Vulkan;

namespace Battleship.Render;

/// <summary>Post chain: scene → offscreen target, half-res bright+blurH, blurV, then composite into the swapchain pass (UI draws on top).</summary>
public sealed unsafe partial class Renderer
{
    bool haveBloom; bool bloomEnabled = true; public bool BloomEnabled { get => bloomEnabled; set => bloomEnabled = value; }
    RenderPass scenePass, bloomPass;
    Image sceneImg, bloomAImg, bloomBImg; DeviceMemory sceneMem, bloomAMem, bloomBMem; ImageView sceneView, bloomAView, bloomBView;
    Framebuffer sceneFb, bloomAFb, bloomBFb; Extent2D bloomExtent;
    ShaderModule bloomVs, bloomBrightM, bloomBlurM, bloomCompM; Pipeline bloomBrightP, bloomBlurP, bloomCompP;
    DescriptorSet setBright, setBlurV, setComp; Sampler clampSampler;

    // ── compute bloom: quarter-res RGBA32F buffers, three dispatches (threshold+downsample, blur H, blur V) ──
    /// <summary>True when the compute bloom is active (falls back to the three render passes if compute setup failed or BATTLESHIP_GFXBLOOM is set).</summary>
    bool computeBloom; public bool ComputeBloom { get => computeBloom; set => computeBloom = value; }
    ShaderModule cDownM, cHM, cVM, cCompM; Pipeline cDownP, cHP, cVP, cCompP;
    DescriptorSetLayout cdsl; PipelineLayout clayout; DescriptorPool cpool; DescriptorSet[] cSets = new DescriptorSet[Frames * 3]; DescriptorSet setCompC;
    Silk.NET.Vulkan.Buffer cbufA, cbufB; DeviceMemory cmemA, cmemB; uint qw, qh;

    public void InitBloomCompute(byte[] down, byte[] blurH, byte[] blurV, byte[] composite)
    {
        if (Environment.GetEnvironmentVariable("BATTLESHIP_GFXBLOOM") != null || !haveBloom) return;
        try
        {
            var b = stackalloc DescriptorSetLayoutBinding[4];
            b[0] = new DescriptorSetLayoutBinding { Binding = 0, DescriptorType = DescriptorType.UniformBuffer, DescriptorCount = 1, StageFlags = ShaderStageFlags.ComputeBit };
            b[1] = new DescriptorSetLayoutBinding { Binding = 1, DescriptorType = DescriptorType.StorageBuffer, DescriptorCount = 1, StageFlags = ShaderStageFlags.ComputeBit };
            b[2] = new DescriptorSetLayoutBinding { Binding = 2, DescriptorType = DescriptorType.StorageBuffer, DescriptorCount = 1, StageFlags = ShaderStageFlags.ComputeBit };
            b[3] = new DescriptorSetLayoutBinding { Binding = 3, DescriptorType = DescriptorType.CombinedImageSampler, DescriptorCount = 1, StageFlags = ShaderStageFlags.ComputeBit };
            var dli = new DescriptorSetLayoutCreateInfo { SType = StructureType.DescriptorSetLayoutCreateInfo, BindingCount = 4, PBindings = b };
            Check(vk.CreateDescriptorSetLayout(device, &dli, null, out cdsl), "vkCreateDescriptorSetLayout(compute)");
            var l = cdsl; var pli = new PipelineLayoutCreateInfo { SType = StructureType.PipelineLayoutCreateInfo, SetLayoutCount = 1, PSetLayouts = &l };
            Check(vk.CreatePipelineLayout(device, &pli, null, out clayout), "vkCreatePipelineLayout(compute)");
            var ps = stackalloc DescriptorPoolSize[3];
            ps[0] = new DescriptorPoolSize(DescriptorType.UniformBuffer, Frames * 4); ps[1] = new DescriptorPoolSize(DescriptorType.StorageBuffer, Frames * 8); ps[2] = new DescriptorPoolSize(DescriptorType.CombinedImageSampler, Frames * 4);
            var dpi = new DescriptorPoolCreateInfo { SType = StructureType.DescriptorPoolCreateInfo, MaxSets = Frames * 4, PoolSizeCount = 3, PPoolSizes = ps };
            Check(vk.CreateDescriptorPool(device, &dpi, null, out cpool), "vkCreateDescriptorPool(compute)");
            var ls = stackalloc DescriptorSetLayout[Frames * 3]; for (int i = 0; i < Frames * 3; i++) ls[i] = cdsl;
            var ai = new DescriptorSetAllocateInfo { SType = StructureType.DescriptorSetAllocateInfo, DescriptorPool = cpool, DescriptorSetCount = Frames * 3, PSetLayouts = ls };
            fixed (DescriptorSet* cs = cSets) Check(vk.AllocateDescriptorSets(device, &ai, cs), "vkAllocateDescriptorSets(compute)");
            var l1 = dslModel; var ai2 = new DescriptorSetAllocateInfo { SType = StructureType.DescriptorSetAllocateInfo, DescriptorPool = modelPool, DescriptorSetCount = 1, PSetLayouts = &l1 };
            Check(vk.AllocateDescriptorSets(device, &ai2, out setCompC), "vkAllocateDescriptorSets(composite)");
            cDownM = MakeModule(down); cHM = MakeModule(blurH); cVM = MakeModule(blurV); cCompM = MakeModule(composite);
            cDownP = MakeComputePipeline(cDownM); cHP = MakeComputePipeline(cHM); cVP = MakeComputePipeline(cVM);
            cCompP = BuildPipeline(cCompM, false, false, false, bloomVs);
            ComputeBloom = true;
            CreateComputeTargets();
        }
        catch (Exception e) { Console.WriteLine("compute bloom unavailable, using render passes: " + e.Message); ComputeBloom = false; }
    }

    Pipeline MakeComputePipeline(ShaderModule m, PipelineLayout? layoutOverride = null)
    {
        var name = (byte*)SilkMarshal.StringToPtr("Main");
        var ci = new ComputePipelineCreateInfo { SType = StructureType.ComputePipelineCreateInfo, Layout = layoutOverride ?? clayout, Stage = new PipelineShaderStageCreateInfo { SType = StructureType.PipelineShaderStageCreateInfo, Stage = ShaderStageFlags.ComputeBit, Module = m, PName = name } };
        Check(vk.CreateComputePipelines(device, default, 1, &ci, null, out var p), "vkCreateComputePipelines");
        SilkMarshal.Free((nint)name);
        return p;
    }

    void CreateComputeTargets()
    {
        uint mw = extent.Width / 4 + 2, mh = extent.Height / 4 + 2; ulong size = (ulong)mw * mh * 16;
        CreateHostBuffer(size, BufferUsageFlags.StorageBufferBit, out cbufA, out cmemA, out _);
        CreateHostBuffer(size, BufferUsageFlags.StorageBufferBit, out cbufB, out cmemB, out _);
        for (int f = 0; f < Frames; f++)
            for (int p = 0; p < 3; p++)
            {
                var src = p == 1 ? cbufA : cbufB; var dst = p == 1 ? cbufB : cbufA;
                var du = new DescriptorBufferInfo(ubo[f], 0, (ulong)sizeof(SceneGlobals)); var ds = new DescriptorBufferInfo(src, 0, size); var dd = new DescriptorBufferInfo(dst, 0, size);
                var di = new DescriptorImageInfo(clampSampler, sceneView, ImageLayout.ShaderReadOnlyOptimal);
                var wr = stackalloc WriteDescriptorSet[4]; var set = cSets[f * 3 + p];
                wr[0] = new WriteDescriptorSet { SType = StructureType.WriteDescriptorSet, DstSet = set, DstBinding = 0, DescriptorCount = 1, DescriptorType = DescriptorType.UniformBuffer, PBufferInfo = &du };
                wr[1] = new WriteDescriptorSet { SType = StructureType.WriteDescriptorSet, DstSet = set, DstBinding = 1, DescriptorCount = 1, DescriptorType = DescriptorType.StorageBuffer, PBufferInfo = &ds };
                wr[2] = new WriteDescriptorSet { SType = StructureType.WriteDescriptorSet, DstSet = set, DstBinding = 2, DescriptorCount = 1, DescriptorType = DescriptorType.StorageBuffer, PBufferInfo = &dd };
                wr[3] = new WriteDescriptorSet { SType = StructureType.WriteDescriptorSet, DstSet = set, DstBinding = 3, DescriptorCount = 1, DescriptorType = DescriptorType.CombinedImageSampler, PImageInfo = &di };
                vk.UpdateDescriptorSets(device, 4, wr, 0, null);
            }
        WriteSet(setCompC, new DescriptorBufferInfo(cbufA, 0, size), sceneView, sceneView, sceneView);
    }

    void DestroyComputeTargets()
    {
        if (!ComputeBloom) return;
        vk.DestroyBuffer(device, cbufA, null); vk.DestroyBuffer(device, cbufB, null); vk.FreeMemory(device, cmemA, null); vk.FreeMemory(device, cmemB, null);
    }

    void RecordBloomCompute(CommandBuffer cmd)
    {
        qw = Math.Max(1u, sceneExtent.Width / 4); qh = Math.Max(1u, sceneExtent.Height / 4);
        uint gx = (qw + 7) / 8, gy = (qh + 7) / 8;
        // scene (colour attachment writes) and last frame's composite reads → compute
        var mb = new MemoryBarrier { SType = StructureType.MemoryBarrier, SrcAccessMask = AccessFlags.ShaderReadBit | AccessFlags.ShaderWriteBit | AccessFlags.ColorAttachmentWriteBit, DstAccessMask = AccessFlags.ShaderReadBit | AccessFlags.ShaderWriteBit };
        vk.CmdPipelineBarrier(cmd, PipelineStageFlags.FragmentShaderBit | PipelineStageFlags.ColorAttachmentOutputBit | PipelineStageFlags.ComputeShaderBit, PipelineStageFlags.ComputeShaderBit, 0, 1, &mb, 0, null, 0, null);
        var pipes = stackalloc Pipeline[3]; pipes[0] = cDownP; pipes[1] = cHP; pipes[2] = cVP;
        for (int p = 0; p < 3; p++)
        {
            var set = cSets[frame * 3 + p];
            vk.CmdBindPipeline(cmd, PipelineBindPoint.Compute, pipes[p]);
            vk.CmdBindDescriptorSets(cmd, PipelineBindPoint.Compute, clayout, 0, 1, &set, 0, null);
            vk.CmdDispatch(cmd, gx, gy, 1);
            var bar = new MemoryBarrier { SType = StructureType.MemoryBarrier, SrcAccessMask = AccessFlags.ShaderWriteBit, DstAccessMask = AccessFlags.ShaderReadBit };
            vk.CmdPipelineBarrier(cmd, PipelineStageFlags.ComputeShaderBit, p == 2 ? PipelineStageFlags.FragmentShaderBit : PipelineStageFlags.ComputeShaderBit, 0, 1, &bar, 0, null, 0, null);
        }
    }


    public void InitBloom(byte[] vertex, byte[] bright, byte[] blurV, byte[] composite)
    {
        bloomVs = MakeModule(vertex); bloomBrightM = MakeModule(bright); bloomBlurM = MakeModule(blurV); bloomCompM = MakeModule(composite);
        var sci = new SamplerCreateInfo { SType = StructureType.SamplerCreateInfo, MagFilter = Filter.Linear, MinFilter = Filter.Linear, AddressModeU = SamplerAddressMode.ClampToEdge, AddressModeV = SamplerAddressMode.ClampToEdge, AddressModeW = SamplerAddressMode.ClampToEdge, MaxLod = 1f };
        Check(vk.CreateSampler(device, &sci, null, out clampSampler), "vkCreateSampler(bloom)");
        scenePass = MakeColorPass(true); bloomPass = MakeColorPass(false);
        bloomBrightP = BuildPipeline(bloomBrightM, false, false, false, bloomVs, false, bloomPass);
        bloomBlurP = BuildPipeline(bloomBlurM, false, false, false, bloomVs, false, bloomPass);
        bloomCompP = BuildPipeline(bloomCompM, false, false, false, bloomVs);
        var ls = stackalloc DescriptorSetLayout[3]; ls[0] = dslModel; ls[1] = dslModel; ls[2] = dslModel;
        var ai = new DescriptorSetAllocateInfo { SType = StructureType.DescriptorSetAllocateInfo, DescriptorPool = modelPool, DescriptorSetCount = 3, PSetLayouts = ls };
        var outSets = stackalloc DescriptorSet[3];
        Check(vk.AllocateDescriptorSets(device, &ai, outSets), "vkAllocateDescriptorSets(bloom)");
        setBright = outSets[0]; setBlurV = outSets[1]; setComp = outSets[2];
        haveBloom = true;
        CreateBloomTargets();
    }

    RenderPass MakeColorPass(bool withDepth)
    {
        var atts = stackalloc AttachmentDescription[2];
        atts[0] = new AttachmentDescription { Format = format, Samples = SampleCountFlags.Count1Bit, LoadOp = withDepth ? AttachmentLoadOp.Clear : AttachmentLoadOp.DontCare, StoreOp = AttachmentStoreOp.Store, StencilLoadOp = AttachmentLoadOp.DontCare, StencilStoreOp = AttachmentStoreOp.DontCare, InitialLayout = ImageLayout.Undefined, FinalLayout = ImageLayout.ShaderReadOnlyOptimal };
        atts[1] = new AttachmentDescription { Format = DepthFormat, Samples = SampleCountFlags.Count1Bit, LoadOp = AttachmentLoadOp.Clear, StoreOp = AttachmentStoreOp.DontCare, StencilLoadOp = AttachmentLoadOp.DontCare, StencilStoreOp = AttachmentStoreOp.DontCare, InitialLayout = ImageLayout.Undefined, FinalLayout = ImageLayout.DepthStencilAttachmentOptimal };
        var refc = new AttachmentReference(0, ImageLayout.ColorAttachmentOptimal);
        var refd = new AttachmentReference(1, ImageLayout.DepthStencilAttachmentOptimal);
        var sub = new SubpassDescription { PipelineBindPoint = PipelineBindPoint.Graphics, ColorAttachmentCount = 1, PColorAttachments = &refc, PDepthStencilAttachment = withDepth ? &refd : null };
        var deps = stackalloc SubpassDependency[2];
        var early = PipelineStageFlags.ColorAttachmentOutputBit | PipelineStageFlags.EarlyFragmentTestsBit | PipelineStageFlags.LateFragmentTestsBit;
        deps[0] = new SubpassDependency { SrcSubpass = Vk.SubpassExternal, DstSubpass = 0, SrcStageMask = early | PipelineStageFlags.FragmentShaderBit, DstStageMask = early, SrcAccessMask = AccessFlags.ShaderReadBit | AccessFlags.ColorAttachmentWriteBit | AccessFlags.DepthStencilAttachmentWriteBit, DstAccessMask = AccessFlags.ColorAttachmentWriteBit | AccessFlags.DepthStencilAttachmentWriteBit };
        deps[1] = new SubpassDependency { SrcSubpass = 0, DstSubpass = Vk.SubpassExternal, SrcStageMask = PipelineStageFlags.ColorAttachmentOutputBit, DstStageMask = PipelineStageFlags.FragmentShaderBit, SrcAccessMask = AccessFlags.ColorAttachmentWriteBit, DstAccessMask = AccessFlags.ShaderReadBit };
        var rpi = new RenderPassCreateInfo { SType = StructureType.RenderPassCreateInfo, AttachmentCount = withDepth ? 2u : 1u, PAttachments = atts, SubpassCount = 1, PSubpasses = &sub, DependencyCount = 2, PDependencies = deps };
        Check(vk.CreateRenderPass(device, &rpi, null, out var rp), "vkCreateRenderPass(color)");
        return rp;
    }

    void CreateTarget(uint w, uint h, out Image img, out DeviceMemory mem, out ImageView view)
    {
        var ii = new ImageCreateInfo { SType = StructureType.ImageCreateInfo, ImageType = ImageType.Type2D, Format = format, Extent = new Extent3D(w, h, 1), MipLevels = 1, ArrayLayers = 1, Samples = SampleCountFlags.Count1Bit, Tiling = ImageTiling.Optimal, Usage = ImageUsageFlags.ColorAttachmentBit | ImageUsageFlags.SampledBit, SharingMode = SharingMode.Exclusive };
        Check(vk.CreateImage(device, &ii, null, out img), "vkCreateImage(rt)");
        vk.GetImageMemoryRequirements(device, img, out var req);
        var mai = new MemoryAllocateInfo { SType = StructureType.MemoryAllocateInfo, AllocationSize = req.Size, MemoryTypeIndex = FindMem(req.MemoryTypeBits, MemoryPropertyFlags.DeviceLocalBit) };
        Check(vk.AllocateMemory(device, &mai, null, out mem), "vkAllocateMemory(rt)");
        vk.BindImageMemory(device, img, mem, 0);
        var vi = new ImageViewCreateInfo { SType = StructureType.ImageViewCreateInfo, Image = img, ViewType = ImageViewType.Type2D, Format = format, SubresourceRange = new ImageSubresourceRange(ImageAspectFlags.ColorBit, 0, 1, 0, 1) };
        Check(vk.CreateImageView(device, &vi, null, out view), "vkCreateImageView(rt)");
    }

    Framebuffer MakeFb(RenderPass rp, ImageView c, ImageView? d, Extent2D e)
    {
        var at = stackalloc ImageView[2]; at[0] = c; if (d is { } dv) at[1] = dv;
        var fi = new FramebufferCreateInfo { SType = StructureType.FramebufferCreateInfo, RenderPass = rp, AttachmentCount = d != null ? 2u : 1u, PAttachments = at, Width = e.Width, Height = e.Height, Layers = 1 };
        Check(vk.CreateFramebuffer(device, &fi, null, out var fb), "vkCreateFramebuffer(rt)");
        return fb;
    }

    void CreateBloomTargets()
    {
        bloomExtent = new Extent2D(Math.Max(1, extent.Width / 2), Math.Max(1, extent.Height / 2));
        CreateTarget(extent.Width, extent.Height, out sceneImg, out sceneMem, out sceneView);
        CreateTarget(bloomExtent.Width, bloomExtent.Height, out bloomAImg, out bloomAMem, out bloomAView);
        CreateTarget(bloomExtent.Width, bloomExtent.Height, out bloomBImg, out bloomBMem, out bloomBView);
        sceneFb = MakeFb(scenePass, sceneView, depthView, extent);
        bloomAFb = MakeFb(bloomPass, bloomAView, null, bloomExtent);
        bloomBFb = MakeFb(bloomPass, bloomBView, null, bloomExtent);
        var db = new DescriptorBufferInfo(pbuf[0], 0, (ulong)(MaxParticles * ParticleFloats * sizeof(float)));
        WriteSet(setBright, db, sceneView, sceneView, sceneView);
        WriteSet(setBlurV, db, bloomAView, bloomAView, bloomAView);
        WriteSet(setComp, db, sceneView, bloomBView, sceneView);
        if (ComputeBloom) CreateComputeTargets();
        if (ComputeOcean) CreateOceanTargets();
    }

    void WriteSet(DescriptorSet set, DescriptorBufferInfo db, ImageView v1, ImageView v2, ImageView v3)
    {
        var di = stackalloc DescriptorImageInfo[3];
        di[0] = new DescriptorImageInfo(clampSampler, v1, ImageLayout.ShaderReadOnlyOptimal);
        di[1] = new DescriptorImageInfo(clampSampler, v2, ImageLayout.ShaderReadOnlyOptimal);
        di[2] = new DescriptorImageInfo(clampSampler, v3, ImageLayout.ShaderReadOnlyOptimal);
        var wr = stackalloc WriteDescriptorSet[4];
        wr[0] = new WriteDescriptorSet { SType = StructureType.WriteDescriptorSet, DstSet = set, DstBinding = 0, DescriptorCount = 1, DescriptorType = DescriptorType.StorageBuffer, PBufferInfo = &db };
        for (uint i = 0; i < 3; i++)
            wr[i + 1] = new WriteDescriptorSet { SType = StructureType.WriteDescriptorSet, DstSet = set, DstBinding = i + 1, DescriptorCount = 1, DescriptorType = DescriptorType.CombinedImageSampler, PImageInfo = &di[i] };
        vk.UpdateDescriptorSets(device, 4, wr, 0, null);
    }

    void DestroyBloomTargets()
    {
        DestroyComputeTargets(); DestroyOceanTargets();
        vk.DestroyFramebuffer(device, sceneFb, null); vk.DestroyFramebuffer(device, bloomAFb, null); vk.DestroyFramebuffer(device, bloomBFb, null);
        vk.DestroyImageView(device, sceneView, null); vk.DestroyImageView(device, bloomAView, null); vk.DestroyImageView(device, bloomBView, null);
        vk.DestroyImage(device, sceneImg, null); vk.DestroyImage(device, bloomAImg, null); vk.DestroyImage(device, bloomBImg, null);
        vk.FreeMemory(device, sceneMem, null); vk.FreeMemory(device, bloomAMem, null); vk.FreeMemory(device, bloomBMem, null);
    }

    void RecordBloom(CommandBuffer cmd)
    {
        var be = new Extent2D(Math.Max(1u, sceneExtent.Width / 2), Math.Max(1u, sceneExtent.Height / 2));
        var vp = new Viewport(0, 0, be.Width, be.Height, 0, 1); var sc = new Rect2D(default, be);
        var s2 = stackalloc DescriptorSet[2]; s2[0] = sets[frame];
        // pass 1: bright + horizontal blur  (scene → A)
        var b1 = new RenderPassBeginInfo { SType = StructureType.RenderPassBeginInfo, RenderPass = bloomPass, Framebuffer = bloomAFb, RenderArea = sc };
        vk.CmdBeginRenderPass(cmd, &b1, SubpassContents.Inline);
        vk.CmdSetViewport(cmd, 0, 1, &vp); vk.CmdSetScissor(cmd, 0, 1, &sc);
        s2[1] = setBright; vk.CmdBindDescriptorSets(cmd, PipelineBindPoint.Graphics, layout, 0, 2, s2, 0, null);
        vk.CmdBindPipeline(cmd, PipelineBindPoint.Graphics, bloomBrightP); vk.CmdDraw(cmd, 3, 1, 0, 0);
        vk.CmdEndRenderPass(cmd);
        // pass 2: vertical blur (A → B)
        var b2 = new RenderPassBeginInfo { SType = StructureType.RenderPassBeginInfo, RenderPass = bloomPass, Framebuffer = bloomBFb, RenderArea = sc };
        vk.CmdBeginRenderPass(cmd, &b2, SubpassContents.Inline);
        vk.CmdSetViewport(cmd, 0, 1, &vp); vk.CmdSetScissor(cmd, 0, 1, &sc);
        s2[1] = setBlurV; vk.CmdBindDescriptorSets(cmd, PipelineBindPoint.Graphics, layout, 0, 2, s2, 0, null);
        vk.CmdBindPipeline(cmd, PipelineBindPoint.Graphics, bloomBlurP); vk.CmdDraw(cmd, 3, 1, 0, 0);
        vk.CmdEndRenderPass(cmd);
    }

    void RecordComposite(CommandBuffer cmd)
    {
        var s2 = stackalloc DescriptorSet[2]; s2[0] = sets[frame]; s2[1] = ComputeBloom ? setCompC : setComp;
        vk.CmdBindDescriptorSets(cmd, PipelineBindPoint.Graphics, layout, 0, 2, s2, 0, null);
        vk.CmdBindPipeline(cmd, PipelineBindPoint.Graphics, ComputeBloom ? cCompP : bloomCompP); vk.CmdDraw(cmd, 3, 1, 0, 0);
    }

    void DisposeBloom()
    {
        if (!haveBloom) return;
        DisposeOceanCompute(); DisposeBakedSea();
        if (ComputeBloom)
        {
            vk.DestroyPipeline(device, cDownP, null); vk.DestroyPipeline(device, cHP, null); vk.DestroyPipeline(device, cVP, null); vk.DestroyPipeline(device, cCompP, null);
            vk.DestroyShaderModule(device, cDownM, null); vk.DestroyShaderModule(device, cHM, null); vk.DestroyShaderModule(device, cVM, null); vk.DestroyShaderModule(device, cCompM, null);
            vk.DestroyPipelineLayout(device, clayout, null); vk.DestroyDescriptorPool(device, cpool, null); vk.DestroyDescriptorSetLayout(device, cdsl, null);
        }
        vk.DestroyPipeline(device, bloomBrightP, null); vk.DestroyPipeline(device, bloomBlurP, null); vk.DestroyPipeline(device, bloomCompP, null);
        vk.DestroyShaderModule(device, bloomVs, null); vk.DestroyShaderModule(device, bloomBrightM, null); vk.DestroyShaderModule(device, bloomBlurM, null); vk.DestroyShaderModule(device, bloomCompM, null);
        vk.DestroyRenderPass(device, scenePass, null); vk.DestroyRenderPass(device, bloomPass, null); vk.DestroySampler(device, clampSampler, null);
    }
}

public sealed unsafe partial class Renderer
{
    // ── compute ocean: half-resolution packed RGBA8 buffer per frame in flight, upsampled by a cheap blit in the scene pass ──
    /// <summary>True when the ocean is evaluated by compute at half resolution.</summary>
    bool computeOcean; public bool ComputeOcean { get => computeOcean; set => computeOcean = value; }
    ShaderModule oCompM, oBlitVsM, oBlitFsM; Pipeline oCompP, oBlitP;
    Silk.NET.Vulkan.Buffer[] obuf = new Silk.NET.Vulkan.Buffer[Frames]; DeviceMemory[] omem = new DeviceMemory[Frames];
    DescriptorSet[] oCSet = new DescriptorSet[Frames], oBSet = new DescriptorSet[Frames];

    public void InitOceanCompute(byte[] oceanC, byte[] blitModuleSpirv)
    {
        if (!ComputeBloom || Environment.GetEnvironmentVariable("BATTLESHIP_GFXOCEAN") != null) return;
        try
        {
            oCompM = MakeModule(oceanC); oBlitFsM = MakeModule(blitModuleSpirv);
            oCompP = MakeComputePipeline(oCompM);
            oBlitP = BuildPipeline(oBlitFsM, false, false);
            var ls = stackalloc DescriptorSetLayout[Frames]; for (int i = 0; i < Frames; i++) ls[i] = cdsl;
            var ai = new DescriptorSetAllocateInfo { SType = StructureType.DescriptorSetAllocateInfo, DescriptorPool = cpool, DescriptorSetCount = Frames, PSetLayouts = ls };
            fixed (DescriptorSet* cs = oCSet) Check(vk.AllocateDescriptorSets(device, &ai, cs), "vkAllocateDescriptorSets(ocean)");
            var l1 = stackalloc DescriptorSetLayout[Frames]; for (int i = 0; i < Frames; i++) l1[i] = dslModel;
            var ai2 = new DescriptorSetAllocateInfo { SType = StructureType.DescriptorSetAllocateInfo, DescriptorPool = modelPool, DescriptorSetCount = Frames, PSetLayouts = l1 };
            fixed (DescriptorSet* bs = oBSet) Check(vk.AllocateDescriptorSets(device, &ai2, bs), "vkAllocateDescriptorSets(ocean blit)");
            ComputeOcean = true;
            CreateOceanTargets();
        }
        catch (Exception e) { Console.WriteLine("compute ocean unavailable, using the fragment ocean: " + e.Message); ComputeOcean = false; }
    }

    void CreateOceanTargets()
    {
        ulong size = (ulong)((extent.Width + 1) / 2 + 1) * ((extent.Height + 1) / 2 + 1) * 4;
        for (int f = 0; f < Frames; f++)
        {
            CreateHostBuffer(size, BufferUsageFlags.StorageBufferBit, out obuf[f], out omem[f], out _);
            var du = new DescriptorBufferInfo(ubo[f], 0, (ulong)sizeof(SceneGlobals)); var db = new DescriptorBufferInfo(obuf[f], 0, size);
            var di = new DescriptorImageInfo(clampSampler, bloomAView, ImageLayout.ShaderReadOnlyOptimal);
            var wr = stackalloc WriteDescriptorSet[4]; var set = oCSet[f];
            wr[0] = new WriteDescriptorSet { SType = StructureType.WriteDescriptorSet, DstSet = set, DstBinding = 0, DescriptorCount = 1, DescriptorType = DescriptorType.UniformBuffer, PBufferInfo = &du };
            wr[1] = new WriteDescriptorSet { SType = StructureType.WriteDescriptorSet, DstSet = set, DstBinding = 1, DescriptorCount = 1, DescriptorType = DescriptorType.StorageBuffer, PBufferInfo = &db };
            wr[2] = new WriteDescriptorSet { SType = StructureType.WriteDescriptorSet, DstSet = set, DstBinding = 2, DescriptorCount = 1, DescriptorType = DescriptorType.StorageBuffer, PBufferInfo = &db };
            wr[3] = new WriteDescriptorSet { SType = StructureType.WriteDescriptorSet, DstSet = set, DstBinding = 3, DescriptorCount = 1, DescriptorType = DescriptorType.CombinedImageSampler, PImageInfo = &di };
            vk.UpdateDescriptorSets(device, 4, wr, 0, null);
            WriteSet(oBSet[f], db, bloomAView, bloomAView, bloomAView);
        }
        if (bakedReady) WriteBakedSets();
    }

    // The planet backdrop of the ICBM strike reuses the ocean's half-resolution buffer and sets (the two are never drawn in the same frame)
    /// <summary>True when the space backdrop is shaded by compute at half resolution.</summary>
    bool computeBackdrop; public bool ComputeBackdrop { get => computeBackdrop; set => computeBackdrop = value; }
    ShaderModule bCompM, bBlitM; Pipeline bCompP, bBlitP;

    public void InitBackdropCompute(byte[] backdropC, byte[] blit)
    {
        if (!ComputeOcean) return;
        try { bCompM = MakeModule(backdropC); bBlitM = MakeModule(blit); bCompP = MakeComputePipeline(bCompM); bBlitP = BuildPipeline(bBlitM, false, false, false, bloomVs); ComputeBackdrop = true; }
        catch (Exception e) { Console.WriteLine("compute backdrop unavailable: " + e.Message); ComputeBackdrop = false; }
    }

    void DestroyOceanTargets()
    {
        if (!ComputeOcean) return;
        for (int f = 0; f < Frames; f++) { vk.DestroyBuffer(device, obuf[f], null); vk.FreeMemory(device, omem[f], null); }
    }

    void DisposeOceanCompute()
    {
        if (!ComputeOcean) return;
        if (ComputeBackdrop) { vk.DestroyPipeline(device, bCompP, null); vk.DestroyPipeline(device, bBlitP, null); vk.DestroyShaderModule(device, bCompM, null); vk.DestroyShaderModule(device, bBlitM, null); }
        vk.DestroyPipeline(device, oCompP, null); vk.DestroyPipeline(device, oBlitP, null); vk.DestroyShaderModule(device, oCompM, null); vk.DestroyShaderModule(device, oBlitFsM, null);
    }

    /// <summary>Runs before the scene pass: shades the sea at half resolution and makes the result visible to the fragment stage.</summary>
    void RecordOceanCompute(CommandBuffer cmd, Pipeline pipe, DescriptorSet? setOverride = null, PipelineLayout? layoutOverride = null)
    {
        float ow = MathF.Floor((sceneExtent.Width + 1) * 0.5f), oh = MathF.Floor((sceneExtent.Height + 1) * 0.5f);
        var set = setOverride ?? oCSet[frame]; var lay = layoutOverride ?? clayout;
        vk.CmdBindPipeline(cmd, PipelineBindPoint.Compute, pipe);
        vk.CmdBindDescriptorSets(cmd, PipelineBindPoint.Compute, lay, 0, 1, &set, 0, null);
        vk.CmdDispatch(cmd, ((uint)ow + 7) / 8, ((uint)oh + 7) / 8, 1);
        var bar = new MemoryBarrier { SType = StructureType.MemoryBarrier, SrcAccessMask = AccessFlags.ShaderWriteBit, DstAccessMask = AccessFlags.ShaderReadBit };
        vk.CmdPipelineBarrier(cmd, PipelineStageFlags.ComputeShaderBit, PipelineStageFlags.FragmentShaderBit, 0, 1, &bar, 0, null, 0, null);
    }
}

public sealed unsafe partial class Renderer
{
    // ── precomputed sea lighting: baked wave tiles (slope / height / sun visibility x cavity) + an SH sky-irradiance probe ──
    /// <summary>Set by the game: false while the strike cinematic plays, which keeps the analytic ocean.</summary>
    bool bakedSea = true; public bool BakedSea { get => bakedSea; set => bakedSea = value; }
    bool bakedReady; SeaBake? bake;
    Image bkImgL, bkImgH; DeviceMemory bkMemL, bkMemH; ImageView bkViewL, bkViewH;
    DescriptorSetLayout bkDsl; PipelineLayout bkLayout; DescriptorPool bkPool; DescriptorSet[] bkSet = new DescriptorSet[Frames];
    ShaderModule bkM; Pipeline bkP;

    bool UseBakedSea(bool backdrop) => bakedReady && BakedSea && !backdrop;

    public void InitBakedSea(SeaBake b, byte[] oceanBakedSpirv)
    {
        if (!ComputeOcean || Environment.GetEnvironmentVariable("BATTLESHIP_BAKEDSEA") == "0") return;
        try
        {
            bake = b;
            CreateTexture(new CpuImage(SeaBake.N, SeaBake.N, b.Low), false, out bkImgL, out bkMemL, out bkViewL);
            CreateTexture(new CpuImage(SeaBake.N, SeaBake.N, b.High), false, out bkImgH, out bkMemH, out bkViewH);
            var bd = stackalloc DescriptorSetLayoutBinding[4];
            bd[0] = new DescriptorSetLayoutBinding { Binding = 0, DescriptorType = DescriptorType.UniformBuffer, DescriptorCount = 1, StageFlags = ShaderStageFlags.ComputeBit };
            bd[1] = new DescriptorSetLayoutBinding { Binding = 1, DescriptorType = DescriptorType.CombinedImageSampler, DescriptorCount = 1, StageFlags = ShaderStageFlags.ComputeBit };
            bd[2] = new DescriptorSetLayoutBinding { Binding = 2, DescriptorType = DescriptorType.CombinedImageSampler, DescriptorCount = 1, StageFlags = ShaderStageFlags.ComputeBit };
            bd[3] = new DescriptorSetLayoutBinding { Binding = 3, DescriptorType = DescriptorType.StorageBuffer, DescriptorCount = 1, StageFlags = ShaderStageFlags.ComputeBit };
            var dli = new DescriptorSetLayoutCreateInfo { SType = StructureType.DescriptorSetLayoutCreateInfo, BindingCount = 4, PBindings = bd };
            Check(vk.CreateDescriptorSetLayout(device, &dli, null, out bkDsl), "vkCreateDescriptorSetLayout(baked sea)");
            var l = bkDsl; var pli = new PipelineLayoutCreateInfo { SType = StructureType.PipelineLayoutCreateInfo, SetLayoutCount = 1, PSetLayouts = &l };
            Check(vk.CreatePipelineLayout(device, &pli, null, out bkLayout), "vkCreatePipelineLayout(baked sea)");
            var ps = stackalloc DescriptorPoolSize[3];
            ps[0] = new DescriptorPoolSize(DescriptorType.UniformBuffer, Frames); ps[1] = new DescriptorPoolSize(DescriptorType.CombinedImageSampler, Frames * 2); ps[2] = new DescriptorPoolSize(DescriptorType.StorageBuffer, Frames);
            var dpi = new DescriptorPoolCreateInfo { SType = StructureType.DescriptorPoolCreateInfo, MaxSets = Frames, PoolSizeCount = 3, PPoolSizes = ps };
            Check(vk.CreateDescriptorPool(device, &dpi, null, out bkPool), "vkCreateDescriptorPool(baked sea)");
            var ls = stackalloc DescriptorSetLayout[Frames]; for (int i = 0; i < Frames; i++) ls[i] = bkDsl;
            var ai = new DescriptorSetAllocateInfo { SType = StructureType.DescriptorSetAllocateInfo, DescriptorPool = bkPool, DescriptorSetCount = Frames, PSetLayouts = ls };
            fixed (DescriptorSet* bs = bkSet) Check(vk.AllocateDescriptorSets(device, &ai, bs), "vkAllocateDescriptorSets(baked sea)");
            bkM = MakeModule(oceanBakedSpirv); bkP = MakeComputePipeline(bkM, bkLayout);
            bakedReady = true;
            WriteBakedSets();
        }
        catch (Exception e) { Console.WriteLine("baked sea unavailable, using the analytic ocean: " + e.Message); bakedReady = false; }
    }

    void WriteBakedSets()
    {
        ulong size = (ulong)((extent.Width + 1) / 2 + 1) * ((extent.Height + 1) / 2 + 1) * 4;
        for (int f = 0; f < Frames; f++)
        {
            var du = new DescriptorBufferInfo(ubo[f], 0, (ulong)sizeof(SceneGlobals)); var db = new DescriptorBufferInfo(obuf[f], 0, size);
            var dl = new DescriptorImageInfo(texSampler, bkViewL, ImageLayout.ShaderReadOnlyOptimal); var dh = new DescriptorImageInfo(texSampler, bkViewH, ImageLayout.ShaderReadOnlyOptimal);
            var wr = stackalloc WriteDescriptorSet[4]; var set = bkSet[f];
            wr[0] = new WriteDescriptorSet { SType = StructureType.WriteDescriptorSet, DstSet = set, DstBinding = 0, DescriptorCount = 1, DescriptorType = DescriptorType.UniformBuffer, PBufferInfo = &du };
            wr[1] = new WriteDescriptorSet { SType = StructureType.WriteDescriptorSet, DstSet = set, DstBinding = 1, DescriptorCount = 1, DescriptorType = DescriptorType.CombinedImageSampler, PImageInfo = &dl };
            wr[2] = new WriteDescriptorSet { SType = StructureType.WriteDescriptorSet, DstSet = set, DstBinding = 2, DescriptorCount = 1, DescriptorType = DescriptorType.CombinedImageSampler, PImageInfo = &dh };
            wr[3] = new WriteDescriptorSet { SType = StructureType.WriteDescriptorSet, DstSet = set, DstBinding = 3, DescriptorCount = 1, DescriptorType = DescriptorType.StorageBuffer, PBufferInfo = &db };
            vk.UpdateDescriptorSets(device, 4, wr, 0, null);
        }
    }

    /// <summary>Scroll offsets for the two wave tiles, the chop tile's rotation and the baked probe, all computed on the CPU once per frame.</summary>
    void SetBakedConstants(ref SceneGlobals g, float t)
    {
        const float rot = 0.9f;
        g.Oc0 = new System.Numerics.Vector4(t * 0.0265f, t * 0.0159f, t * 0.043f, t * 0.0258f);   // ~1.7 and ~0.7 world units per second along the wind
        g.Oc1 = new System.Numerics.Vector4(MathF.Cos(rot), MathF.Sin(rot), 0, 0);
        var s = bake!.Sh;
        g.Sh0 = new(s[0], 0); g.Sh1 = new(s[1], 0); g.Sh2 = new(s[2], 0); g.Sh3 = new(s[3], 0); g.Sh4 = new(s[4], 0); g.Sh5 = new(s[5], 0); g.Sh6 = new(s[6], 0); g.Sh7 = new(s[7], 0); g.Sh8 = new(s[8], 0);
    }

    void DisposeBakedSea()
    {
        if (!bakedReady) return;
        vk.DestroyPipeline(device, bkP, null); vk.DestroyShaderModule(device, bkM, null); vk.DestroyPipelineLayout(device, bkLayout, null); vk.DestroyDescriptorPool(device, bkPool, null); vk.DestroyDescriptorSetLayout(device, bkDsl, null);
        vk.DestroyImageView(device, bkViewL, null); vk.DestroyImageView(device, bkViewH, null); vk.DestroyImage(device, bkImgL, null); vk.DestroyImage(device, bkImgH, null); vk.FreeMemory(device, bkMemL, null); vk.FreeMemory(device, bkMemH, null);
    }
}
