using Silk.NET.Vulkan;

namespace Battleship.Render;

/// <summary>Post chain: scene → offscreen target, half-res bright+blurH, blurV, then composite into the swapchain pass (UI draws on top).</summary>
public sealed unsafe partial class Renderer
{
    bool haveBloom; public bool BloomEnabled = true;
    RenderPass scenePass, bloomPass;
    Image sceneImg, bloomAImg, bloomBImg; DeviceMemory sceneMem, bloomAMem, bloomBMem; ImageView sceneView, bloomAView, bloomBView;
    Framebuffer sceneFb, bloomAFb, bloomBFb; Extent2D bloomExtent;
    ShaderModule bloomVs, bloomBrightM, bloomBlurM, bloomCompM; Pipeline bloomBrightP, bloomBlurP, bloomCompP;
    DescriptorSet setBright, setBlurV, setComp; Sampler clampSampler;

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
        var s2 = stackalloc DescriptorSet[2]; s2[0] = sets[frame]; s2[1] = setComp;
        vk.CmdBindDescriptorSets(cmd, PipelineBindPoint.Graphics, layout, 0, 2, s2, 0, null);
        vk.CmdBindPipeline(cmd, PipelineBindPoint.Graphics, bloomCompP); vk.CmdDraw(cmd, 3, 1, 0, 0);
    }

    void DisposeBloom()
    {
        if (!haveBloom) return;
        vk.DestroyPipeline(device, bloomBrightP, null); vk.DestroyPipeline(device, bloomBlurP, null); vk.DestroyPipeline(device, bloomCompP, null);
        vk.DestroyShaderModule(device, bloomVs, null); vk.DestroyShaderModule(device, bloomBrightM, null); vk.DestroyShaderModule(device, bloomBlurM, null); vk.DestroyShaderModule(device, bloomCompM, null);
        vk.DestroyRenderPass(device, scenePass, null); vk.DestroyRenderPass(device, bloomPass, null); vk.DestroySampler(device, clampSampler, null);
    }
}
