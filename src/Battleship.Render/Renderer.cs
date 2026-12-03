using System.Runtime.InteropServices;
using Silk.NET.Core.Native;
using Silk.NET.Vulkan;
using Buffer = Silk.NET.Vulkan.Buffer;
using Semaphore = Silk.NET.Vulkan.Semaphore;

namespace Battleship.Render;

public delegate IntPtr SurfaceFactory(IntPtr vkInstance);
[StructLayout(LayoutKind.Sequential)]
public struct SceneGlobals
{
    public System.Numerics.Vector4 CamPos, CamRight, CamUp, CamFwd, Proj, Misc, Ult0, Ult1, Ult2;
    public System.Numerics.Vector4 ShA0, ShB0, ShA1, ShB1, ShA2, ShB2, ShA3, ShB3, ShA4, ShB4, ShA5, ShB5, ShA6, ShB6, ShA7, ShB7, Post;
    public System.Numerics.Vector4 Cin0, Cin1, Cin2, Cin3, Cin4, Cin5, Cin6;
    public System.Numerics.Vector4 Oc0, Oc1, Oc2, Oc3, Oc4, Oc5;
    public System.Numerics.Vector4 Sh0, Sh1, Sh2, Sh3, Sh4, Sh5, Sh6, Sh7, Sh8;
}

/// <summary>Minimal Vulkan renderer (MoltenVK-aware): swapchain + one fullscreen pass driven by a Yotsuba SPIR-V module.</summary>
public sealed unsafe partial class Renderer : IGpuRenderer
{
    const int Frames = 2;
    /// <summary>Up to 8 water shadows, two vec4 each (see SceneGlobals.ShA0/ShB0).</summary>
    /// <summary>Fraction of the display resolution the scene renders at (0.4..1); the composite pass upscales.</summary>
    float renderScale = 1f; public float RenderScale { get => renderScale; set => renderScale = value; }
    Extent2D sceneExtent;
    readonly System.Numerics.Vector4[] shadows = new System.Numerics.Vector4[16]; public System.Numerics.Vector4[] Shadows => shadows;
    /// <summary>Platform hook for resolving the Vulkan loader (iOS links MoltenVK statically and resolves symbols from the main program).</summary>
    public static Func<Vk>? VkApiFactory;
    readonly Vk vk = (VkApiFactory ?? Vk.GetApi)();
    Instance instance; PhysicalDevice phys; Device device; Queue queue; uint qfam;
    SurfaceKHR surface; Silk.NET.Vulkan.Extensions.KHR.KhrSurface? ksurface; Silk.NET.Vulkan.Extensions.KHR.KhrSwapchain? kswap;
    SwapchainKHR swapchain; Image[] images = []; ImageView[] views = []; Framebuffer[] fbs = [];
    Format format; Extent2D extent; RenderPass pass;
    DescriptorSetLayout dsl; PipelineLayout layout; Pipeline oceanPipeline; DescriptorPool pool;
    ShaderModule oceanModule, shipModule, uiModule; Pipeline shipPipeline, uiPipeline;
    const int MaxUi = 16384; Buffer[] uibuf = new Buffer[Frames]; DeviceMemory[] uimem = new DeviceMemory[Frames]; float*[] uiptr = new float*[Frames];
    Image depthImg; DeviceMemory depthMem; ImageView depthView; const Format DepthFormat = Format.D32Sfloat;
    const int MaxVerts = 120000; Buffer[] vbuf = new Buffer[Frames]; DeviceMemory[] vmem = new DeviceMemory[Frames]; float*[] vptr = new float*[Frames];
    CommandPool cmdPool; CommandBuffer[] cmds = new CommandBuffer[Frames];
    Semaphore[] imgAvail = new Semaphore[Frames]; Semaphore[] renderDone = new Semaphore[Frames]; Fence[] fences = new Fence[Frames];
    Buffer[] ubo = new Buffer[Frames]; DeviceMemory[] uboMem = new DeviceMemory[Frames]; void*[] uboPtr = new void*[Frames]; DescriptorSet[] sets = new DescriptorSet[Frames];
    int frame; readonly Func<(int, int)> sizeProvider; readonly Action<IntPtr, IntPtr> destroySurface;

    ShaderModule MakeModule(byte[] spirv)
    {
        fixed (byte* code = spirv)
        {
            var smi = new ShaderModuleCreateInfo { SType = StructureType.ShaderModuleCreateInfo, CodeSize = (nuint)spirv.Length, PCode = (uint*)code };
            Check(vk.CreateShaderModule(device, &smi, null, out var m), "vkCreateShaderModule");
            return m;
        }
    }

    void CreateDepth()
    {
        var ii = new ImageCreateInfo { SType = StructureType.ImageCreateInfo, ImageType = ImageType.Type2D, Format = DepthFormat, Extent = new Extent3D(extent.Width, extent.Height, 1), MipLevels = 1, ArrayLayers = 1, Samples = SampleCountFlags.Count1Bit, Tiling = ImageTiling.Optimal, Usage = ImageUsageFlags.DepthStencilAttachmentBit, SharingMode = SharingMode.Exclusive };
        Check(vk.CreateImage(device, &ii, null, out depthImg), "vkCreateImage(depth)");
        vk.GetImageMemoryRequirements(device, depthImg, out var req);
        var mai = new MemoryAllocateInfo { SType = StructureType.MemoryAllocateInfo, AllocationSize = req.Size, MemoryTypeIndex = FindMem(req.MemoryTypeBits, MemoryPropertyFlags.DeviceLocalBit) };
        Check(vk.AllocateMemory(device, &mai, null, out depthMem), "vkAllocateMemory(depth)");
        vk.BindImageMemory(device, depthImg, depthMem, 0);
        var vi = new ImageViewCreateInfo { SType = StructureType.ImageViewCreateInfo, Image = depthImg, ViewType = ImageViewType.Type2D, Format = DepthFormat, SubresourceRange = new ImageSubresourceRange(ImageAspectFlags.DepthBit, 0, 1, 0, 1) };
        Check(vk.CreateImageView(device, &vi, null, out depthView), "vkCreateImageView(depth)");
    }

    static void Check(Result r, string what) { if (r != Result.Success) throw new Exception($"{what}: {r}"); }

    public Renderer(string[] sdlExtensions, SurfaceFactory makeSurface, Action<IntPtr, IntPtr> destroySurface, Func<(int, int)> sizeProvider, byte[] oceanSpirv, byte[] shipSpirv, byte[] uiSpirv, byte[]? pbrSpirv = null)
    {
        this.sizeProvider = sizeProvider; this.destroySurface = destroySurface;
        uint en = 0; vk.EnumerateInstanceExtensionProperties((byte*)null, &en, null);
        var eprops = new ExtensionProperties[en]; fixed (ExtensionProperties* ep = eprops) vk.EnumerateInstanceExtensionProperties((byte*)null, &en, ep);
        var have = eprops.Select(e => SilkMarshal.PtrToString((nint)e.ExtensionName)).ToHashSet();
        bool portability = have.Contains("VK_KHR_portability_enumeration");
        var exts = sdlExtensions.ToList();
        foreach (var x in new[] { "VK_KHR_portability_enumeration", "VK_KHR_get_physical_device_properties2" }) if (have.Contains(x) && !exts.Contains(x)) exts.Add(x);
        var pExts = (byte**)SilkMarshal.StringArrayToPtr(exts.ToArray());
        var appName = (byte*)SilkMarshal.StringToPtr("Battleship");
        var app = new ApplicationInfo { SType = StructureType.ApplicationInfo, PApplicationName = appName, ApiVersion = Vk.Version11 };
        var ici = new InstanceCreateInfo
        {
            SType = StructureType.InstanceCreateInfo, PApplicationInfo = &app, EnabledExtensionCount = (uint)exts.Count, PpEnabledExtensionNames = pExts,
            Flags = portability ? InstanceCreateFlags.EnumeratePortabilityBitKhr : 0
        };
        Check(vk.CreateInstance(&ici, null, out instance), "vkCreateInstance");
        surface = new SurfaceKHR((ulong)makeSurface(instance.Handle));
        vk.TryGetInstanceExtension(instance, out ksurface);

        uint n = 0; vk.EnumeratePhysicalDevices(instance, &n, null);
        var devs = new PhysicalDevice[n]; fixed (PhysicalDevice* p = devs) vk.EnumeratePhysicalDevices(instance, &n, p);
        phys = devs[0];
        uint qn = 0; vk.GetPhysicalDeviceQueueFamilyProperties(phys, &qn, null);
        var qps = new QueueFamilyProperties[qn]; fixed (QueueFamilyProperties* p = qps) vk.GetPhysicalDeviceQueueFamilyProperties(phys, &qn, p);
        for (uint i = 0; i < qn; i++)
        {
            ksurface!.GetPhysicalDeviceSurfaceSupport(phys, i, surface, out var ok);
            if (qps[i].QueueFlags.HasFlag(QueueFlags.GraphicsBit) && ok) { qfam = i; break; }
        }
        float prio = 1f;
        var qci = new DeviceQueueCreateInfo { SType = StructureType.DeviceQueueCreateInfo, QueueFamilyIndex = qfam, QueueCount = 1, PQueuePriorities = &prio };
        var dExts = new List<string> { "VK_KHR_swapchain" };
        uint dn = 0; vk.EnumerateDeviceExtensionProperties(phys, (byte*)null, &dn, null);
        var props = new ExtensionProperties[dn]; fixed (ExtensionProperties* p = props) vk.EnumerateDeviceExtensionProperties(phys, (byte*)null, &dn, p);
        if (props.Any(e => SilkMarshal.PtrToString((nint)e.ExtensionName) == "VK_KHR_portability_subset")) dExts.Add("VK_KHR_portability_subset");
        var pD = (byte**)SilkMarshal.StringArrayToPtr(dExts.ToArray());
        vk.GetPhysicalDeviceFeatures(phys, out var supported);
        anisotropy = supported.SamplerAnisotropy;
        var enabled = new PhysicalDeviceFeatures { SamplerAnisotropy = anisotropy };
        var dci = new DeviceCreateInfo { SType = StructureType.DeviceCreateInfo, QueueCreateInfoCount = 1, PQueueCreateInfos = &qci, EnabledExtensionCount = (uint)dExts.Count, PpEnabledExtensionNames = pD, PEnabledFeatures = &enabled };
        Check(vk.CreateDevice(phys, &dci, null, out device), "vkCreateDevice");
        vk.GetDeviceQueue(device, qfam, 0, out queue);
        vk.TryGetDeviceExtension(instance, device, out kswap);

        oceanModule = MakeModule(oceanSpirv); shipModule = MakeModule(shipSpirv); uiModule = MakeModule(uiSpirv);
        if (pbrSpirv != null) pbrModule = MakeModule(pbrSpirv);
        CreateSwapchain();
        CreatePipeline();
        CreateFrameResources();
    }

    void CreateSwapchain()
    {
        ksurface!.GetPhysicalDeviceSurfaceCapabilities(phys, surface, out var caps);
        uint fn = 0; ksurface.GetPhysicalDeviceSurfaceFormats(phys, surface, &fn, null);
        var fmts = new SurfaceFormatKHR[fn]; fixed (SurfaceFormatKHR* p = fmts) ksurface.GetPhysicalDeviceSurfaceFormats(phys, surface, &fn, p);
        var chosen = fmts.FirstOrDefault(f => f.Format == Format.B8G8R8A8Unorm, fmts[0]);
        format = chosen.Format;
        var (w, h) = sizeProvider();
        extent = caps.CurrentExtent.Width != uint.MaxValue ? caps.CurrentExtent : new Extent2D((uint)w, (uint)h);
        uint count = Math.Max(caps.MinImageCount + 1, 2); if (caps.MaxImageCount > 0) count = Math.Min(count, caps.MaxImageCount);
        var sci = new SwapchainCreateInfoKHR
        {
            SType = StructureType.SwapchainCreateInfoKhr, Surface = surface, MinImageCount = count, ImageFormat = format, ImageColorSpace = chosen.ColorSpace,
            ImageExtent = extent, ImageArrayLayers = 1, ImageUsage = ImageUsageFlags.ColorAttachmentBit | ImageUsageFlags.TransferSrcBit, ImageSharingMode = SharingMode.Exclusive,
            PreTransform = caps.CurrentTransform, CompositeAlpha = CompositeAlphaFlagsKHR.OpaqueBitKhr, PresentMode = PresentModeKHR.FifoKhr, Clipped = true
        };
        Check(kswap!.CreateSwapchain(device, &sci, null, out swapchain), "vkCreateSwapchainKHR");
        uint ic = 0; kswap.GetSwapchainImages(device, swapchain, &ic, null);
        images = new Image[ic]; fixed (Image* p = images) kswap.GetSwapchainImages(device, swapchain, &ic, p);
        views = new ImageView[ic];
        for (int i = 0; i < ic; i++)
        {
            var vi = new ImageViewCreateInfo
            {
                SType = StructureType.ImageViewCreateInfo, Image = images[i], ViewType = ImageViewType.Type2D, Format = format,
                SubresourceRange = new ImageSubresourceRange(ImageAspectFlags.ColorBit, 0, 1, 0, 1)
            };
            Check(vk.CreateImageView(device, &vi, null, out views[i]), "vkCreateImageView");
        }
        CreateDepth();
        if (pass.Handle == 0) CreateRenderPass();
        fbs = new Framebuffer[ic];
        for (int i = 0; i < ic; i++)
        {
            var at = stackalloc ImageView[2]; at[0] = views[i]; at[1] = depthView;
            var fi = new FramebufferCreateInfo { SType = StructureType.FramebufferCreateInfo, RenderPass = pass, AttachmentCount = 2, PAttachments = at, Width = extent.Width, Height = extent.Height, Layers = 1 };
            Check(vk.CreateFramebuffer(device, &fi, null, out fbs[i]), "vkCreateFramebuffer");
        }
        if (haveBloom) CreateBloomTargets();
    }

    void CreateRenderPass()
    {
        var att = new AttachmentDescription
        {
            Format = format, Samples = SampleCountFlags.Count1Bit, LoadOp = AttachmentLoadOp.Clear, StoreOp = AttachmentStoreOp.Store,
            StencilLoadOp = AttachmentLoadOp.DontCare, StencilStoreOp = AttachmentStoreOp.DontCare, InitialLayout = ImageLayout.Undefined, FinalLayout = ImageLayout.PresentSrcKhr
        };
        var datt = new AttachmentDescription { Format = DepthFormat, Samples = SampleCountFlags.Count1Bit, LoadOp = AttachmentLoadOp.Clear, StoreOp = AttachmentStoreOp.DontCare, StencilLoadOp = AttachmentLoadOp.DontCare, StencilStoreOp = AttachmentStoreOp.DontCare, InitialLayout = ImageLayout.Undefined, FinalLayout = ImageLayout.DepthStencilAttachmentOptimal };
        var atts = stackalloc AttachmentDescription[2]; atts[0] = att; atts[1] = datt;
        var refc = new AttachmentReference(0, ImageLayout.ColorAttachmentOptimal);
        var refd = new AttachmentReference(1, ImageLayout.DepthStencilAttachmentOptimal);
        var sub = new SubpassDescription { PipelineBindPoint = PipelineBindPoint.Graphics, ColorAttachmentCount = 1, PColorAttachments = &refc, PDepthStencilAttachment = &refd };
        var dep = new SubpassDependency
        {
            SrcSubpass = Vk.SubpassExternal, DstSubpass = 0, SrcStageMask = PipelineStageFlags.ColorAttachmentOutputBit | PipelineStageFlags.EarlyFragmentTestsBit, DstStageMask = PipelineStageFlags.ColorAttachmentOutputBit | PipelineStageFlags.EarlyFragmentTestsBit,
            SrcAccessMask = AccessFlags.ColorAttachmentWriteBit | AccessFlags.DepthStencilAttachmentWriteBit, DstAccessMask = AccessFlags.ColorAttachmentWriteBit | AccessFlags.DepthStencilAttachmentWriteBit
        };
        var rpi = new RenderPassCreateInfo { SType = StructureType.RenderPassCreateInfo, AttachmentCount = 2, PAttachments = atts, SubpassCount = 1, PSubpasses = &sub, DependencyCount = 1, PDependencies = &dep };
        Check(vk.CreateRenderPass(device, &rpi, null, out pass), "vkCreateRenderPass");
    }

    void CreatePipeline()
    {
        var bind = stackalloc DescriptorSetLayoutBinding[5];
        bind[0] = new DescriptorSetLayoutBinding { Binding = 0, DescriptorType = DescriptorType.UniformBuffer, DescriptorCount = 1, StageFlags = ShaderStageFlags.VertexBit | ShaderStageFlags.FragmentBit };
        bind[1] = new DescriptorSetLayoutBinding { Binding = 1, DescriptorType = DescriptorType.StorageBuffer, DescriptorCount = 1, StageFlags = ShaderStageFlags.VertexBit };
        bind[2] = new DescriptorSetLayoutBinding { Binding = 2, DescriptorType = DescriptorType.StorageBuffer, DescriptorCount = 1, StageFlags = ShaderStageFlags.VertexBit };
        bind[3] = new DescriptorSetLayoutBinding { Binding = 3, DescriptorType = DescriptorType.StorageBuffer, DescriptorCount = 1, StageFlags = ShaderStageFlags.VertexBit };
        bind[4] = new DescriptorSetLayoutBinding { Binding = 4, DescriptorType = DescriptorType.StorageBuffer, DescriptorCount = 1, StageFlags = ShaderStageFlags.VertexBit };
        var dli = new DescriptorSetLayoutCreateInfo { SType = StructureType.DescriptorSetLayoutCreateInfo, BindingCount = 5, PBindings = bind };
        Check(vk.CreateDescriptorSetLayout(device, &dli, null, out dsl), "vkCreateDescriptorSetLayout");
        CreateModelLayouts();
        var ls = stackalloc DescriptorSetLayout[2]; ls[0] = dsl; ls[1] = dslModel;
        var pli = new PipelineLayoutCreateInfo { SType = StructureType.PipelineLayoutCreateInfo, SetLayoutCount = 2, PSetLayouts = ls };
        Check(vk.CreatePipelineLayout(device, &pli, null, out layout), "vkCreatePipelineLayout");

        if (HasModels) modelPipeline = BuildPipeline(pbrModule, true, false);
        oceanPipeline = BuildPipeline(oceanModule, false, false);
        shipPipeline = BuildPipeline(shipModule, true, false);
        uiPipeline = BuildPipeline(uiModule, false, true);
    }

    Pipeline BuildPipeline(ShaderModule module, bool depth, bool blend, bool premul = false, ShaderModule? vertexModule = null, bool noDepthWrite = false, RenderPass? rp = null)
    {
        var vname = (byte*)SilkMarshal.StringToPtr("Vertex"); var fname = (byte*)SilkMarshal.StringToPtr("Fragment");
        var stages = stackalloc PipelineShaderStageCreateInfo[2];
        stages[0] = new PipelineShaderStageCreateInfo { SType = StructureType.PipelineShaderStageCreateInfo, Stage = ShaderStageFlags.VertexBit, Module = vertexModule ?? module, PName = vname };
        stages[1] = new PipelineShaderStageCreateInfo { SType = StructureType.PipelineShaderStageCreateInfo, Stage = ShaderStageFlags.FragmentBit, Module = module, PName = fname };
        var vi = new PipelineVertexInputStateCreateInfo { SType = StructureType.PipelineVertexInputStateCreateInfo };
        var ia = new PipelineInputAssemblyStateCreateInfo { SType = StructureType.PipelineInputAssemblyStateCreateInfo, Topology = PrimitiveTopology.TriangleList };
        var vp = new PipelineViewportStateCreateInfo { SType = StructureType.PipelineViewportStateCreateInfo, ViewportCount = 1, ScissorCount = 1 };
        var rs = new PipelineRasterizationStateCreateInfo { SType = StructureType.PipelineRasterizationStateCreateInfo, PolygonMode = PolygonMode.Fill, CullMode = CullModeFlags.None, FrontFace = FrontFace.CounterClockwise, LineWidth = 1f };
        var ms = new PipelineMultisampleStateCreateInfo { SType = StructureType.PipelineMultisampleStateCreateInfo, RasterizationSamples = SampleCountFlags.Count1Bit };
        var cba = new PipelineColorBlendAttachmentState { BlendEnable = blend, SrcColorBlendFactor = premul ? BlendFactor.One : BlendFactor.SrcAlpha, DstColorBlendFactor = BlendFactor.OneMinusSrcAlpha, ColorBlendOp = BlendOp.Add, SrcAlphaBlendFactor = BlendFactor.One, DstAlphaBlendFactor = BlendFactor.OneMinusSrcAlpha, AlphaBlendOp = BlendOp.Add, ColorWriteMask = ColorComponentFlags.RBit | ColorComponentFlags.GBit | ColorComponentFlags.BBit | ColorComponentFlags.ABit };
        var cb = new PipelineColorBlendStateCreateInfo { SType = StructureType.PipelineColorBlendStateCreateInfo, AttachmentCount = 1, PAttachments = &cba };
        var dyn = stackalloc DynamicState[2] { DynamicState.Viewport, DynamicState.Scissor };
        var ds = new PipelineDynamicStateCreateInfo { SType = StructureType.PipelineDynamicStateCreateInfo, DynamicStateCount = 2, PDynamicStates = dyn };
        var dss = new PipelineDepthStencilStateCreateInfo { SType = StructureType.PipelineDepthStencilStateCreateInfo, DepthTestEnable = depth, DepthWriteEnable = depth && !noDepthWrite, DepthCompareOp = CompareOp.Less };
        var gpi = new GraphicsPipelineCreateInfo
        {
            SType = StructureType.GraphicsPipelineCreateInfo, StageCount = 2, PStages = stages, PVertexInputState = &vi, PInputAssemblyState = &ia, PViewportState = &vp,
            PRasterizationState = &rs, PMultisampleState = &ms, PColorBlendState = &cb, PDynamicState = &ds, PDepthStencilState = &dss, Layout = layout, RenderPass = rp ?? pass, Subpass = 0
        };
        Check(vk.CreateGraphicsPipelines(device, default, 1, &gpi, null, out var pipe), "vkCreateGraphicsPipelines");
        return pipe;
    }

    uint FindMem(uint bits, MemoryPropertyFlags want)
    {
        vk.GetPhysicalDeviceMemoryProperties(phys, out var mp);
        for (uint i = 0; i < mp.MemoryTypeCount; i++)
            if ((bits & (1u << (int)i)) != 0 && mp.MemoryTypes[(int)i].PropertyFlags.HasFlag(want)) return i;
        throw new Exception("no memory type");
    }

    void CreateFrameResources()
    {
        var cpi = new CommandPoolCreateInfo { SType = StructureType.CommandPoolCreateInfo, Flags = CommandPoolCreateFlags.ResetCommandBufferBit, QueueFamilyIndex = qfam };
        Check(vk.CreateCommandPool(device, &cpi, null, out cmdPool), "vkCreateCommandPool");
        var cai = new CommandBufferAllocateInfo { SType = StructureType.CommandBufferAllocateInfo, CommandPool = cmdPool, Level = CommandBufferLevel.Primary, CommandBufferCount = Frames };
        fixed (CommandBuffer* p = cmds) Check(vk.AllocateCommandBuffers(device, &cai, p), "vkAllocateCommandBuffers");
        var psz = stackalloc DescriptorPoolSize[2]; psz[0] = new DescriptorPoolSize(DescriptorType.UniformBuffer, Frames); psz[1] = new DescriptorPoolSize(DescriptorType.StorageBuffer, Frames * 4);
        var dpi = new DescriptorPoolCreateInfo { SType = StructureType.DescriptorPoolCreateInfo, MaxSets = Frames, PoolSizeCount = 2, PPoolSizes = psz };
        Check(vk.CreateDescriptorPool(device, &dpi, null, out pool), "vkCreateDescriptorPool");
        var si = new SemaphoreCreateInfo { SType = StructureType.SemaphoreCreateInfo };
        var fi = new FenceCreateInfo { SType = StructureType.FenceCreateInfo, Flags = FenceCreateFlags.SignaledBit };
        for (int i = 0; i < Frames; i++)
        {
            vk.CreateSemaphore(device, &si, null, out imgAvail[i]); vk.CreateSemaphore(device, &si, null, out renderDone[i]); vk.CreateFence(device, &fi, null, out fences[i]);
            var bi = new BufferCreateInfo { SType = StructureType.BufferCreateInfo, Size = (ulong)sizeof(SceneGlobals), Usage = BufferUsageFlags.UniformBufferBit, SharingMode = SharingMode.Exclusive };
            Check(vk.CreateBuffer(device, &bi, null, out ubo[i]), "vkCreateBuffer");
            vk.GetBufferMemoryRequirements(device, ubo[i], out var req);
            var mai = new MemoryAllocateInfo { SType = StructureType.MemoryAllocateInfo, AllocationSize = req.Size, MemoryTypeIndex = FindMem(req.MemoryTypeBits, MemoryPropertyFlags.HostVisibleBit | MemoryPropertyFlags.HostCoherentBit) };
            Check(vk.AllocateMemory(device, &mai, null, out uboMem[i]), "vkAllocateMemory");
            vk.BindBufferMemory(device, ubo[i], uboMem[i], 0);
            void* mapped; vk.MapMemory(device, uboMem[i], 0, (ulong)sizeof(SceneGlobals), 0, &mapped); uboPtr[i] = mapped;
            var l = dsl; var ai = new DescriptorSetAllocateInfo { SType = StructureType.DescriptorSetAllocateInfo, DescriptorPool = pool, DescriptorSetCount = 1, PSetLayouts = &l };
            Check(vk.AllocateDescriptorSets(device, &ai, out sets[i]), "vkAllocateDescriptorSets");
            ulong vsize = (ulong)(MaxVerts * 9 * sizeof(float));
            var vbi = new BufferCreateInfo { SType = StructureType.BufferCreateInfo, Size = vsize, Usage = BufferUsageFlags.StorageBufferBit, SharingMode = SharingMode.Exclusive };
            Check(vk.CreateBuffer(device, &vbi, null, out vbuf[i]), "vkCreateBuffer(verts)");
            vk.GetBufferMemoryRequirements(device, vbuf[i], out var vreq);
            var vmai = new MemoryAllocateInfo { SType = StructureType.MemoryAllocateInfo, AllocationSize = vreq.Size, MemoryTypeIndex = FindMem(vreq.MemoryTypeBits, MemoryPropertyFlags.HostVisibleBit | MemoryPropertyFlags.HostCoherentBit) };
            Check(vk.AllocateMemory(device, &vmai, null, out vmem[i]), "vkAllocateMemory(verts)");
            vk.BindBufferMemory(device, vbuf[i], vmem[i], 0);
            void* vm; vk.MapMemory(device, vmem[i], 0, vsize, 0, &vm); vptr[i] = (float*)vm;
            ulong usize = (ulong)(MaxUi * 12 * sizeof(float));
            var ubi = new BufferCreateInfo { SType = StructureType.BufferCreateInfo, Size = usize, Usage = BufferUsageFlags.StorageBufferBit, SharingMode = SharingMode.Exclusive };
            Check(vk.CreateBuffer(device, &ubi, null, out uibuf[i]), "vkCreateBuffer(ui)");
            vk.GetBufferMemoryRequirements(device, uibuf[i], out var ureq);
            var umai = new MemoryAllocateInfo { SType = StructureType.MemoryAllocateInfo, AllocationSize = ureq.Size, MemoryTypeIndex = FindMem(ureq.MemoryTypeBits, MemoryPropertyFlags.HostVisibleBit | MemoryPropertyFlags.HostCoherentBit) };
            Check(vk.AllocateMemory(device, &umai, null, out uimem[i]), "vkAllocateMemory(ui)");
            vk.BindBufferMemory(device, uibuf[i], uimem[i], 0);
            void* um; vk.MapMemory(device, uimem[i], 0, usize, 0, &um); uiptr[i] = (float*)um;
            var dbu = new DescriptorBufferInfo(uibuf[i], 0, usize);
            var dbi = new DescriptorBufferInfo(ubo[i], 0, (ulong)sizeof(SceneGlobals));
            var dbv = new DescriptorBufferInfo(vbuf[i], 0, vsize);
            var wr = stackalloc WriteDescriptorSet[3];
            wr[0] = new WriteDescriptorSet { SType = StructureType.WriteDescriptorSet, DstSet = sets[i], DstBinding = 0, DescriptorCount = 1, DescriptorType = DescriptorType.UniformBuffer, PBufferInfo = &dbi };
            wr[1] = new WriteDescriptorSet { SType = StructureType.WriteDescriptorSet, DstSet = sets[i], DstBinding = 1, DescriptorCount = 1, DescriptorType = DescriptorType.StorageBuffer, PBufferInfo = &dbv };
            wr[2] = new WriteDescriptorSet { SType = StructureType.WriteDescriptorSet, DstSet = sets[i], DstBinding = 2, DescriptorCount = 1, DescriptorType = DescriptorType.StorageBuffer, PBufferInfo = &dbu };
            vk.UpdateDescriptorSets(device, 3, wr, 0, null);
        }
        if (HasModels) CreateInstanceBuffers();
        CreateParticleBuffers();
    }

    void DestroySwapchain()
    {
        if (haveBloom) DestroyBloomTargets();
        vk.DestroyImageView(device, depthView, null); vk.DestroyImage(device, depthImg, null); vk.FreeMemory(device, depthMem, null);
        foreach (var f in fbs) vk.DestroyFramebuffer(device, f, null);
        foreach (var v in views) vk.DestroyImageView(device, v, null);
        kswap!.DestroySwapchain(device, swapchain, null);
    }

    void Recreate()
    {
        vk.DeviceWaitIdle(device);
        DestroySwapchain();
        CreateSwapchain();
    }

    // ── Ultimate layers: each ability owns a stack of fullscreen shader passes (premultiplied blend over the scene) ──
    readonly List<(ShaderModule[] Modules, Pipeline[] Pipes)> ultSets = new();
    /// <summary>Index returned by <see cref="AddUltimate"/> to draw this frame, or -1 for none.</summary>
    int activeUltimate = -1; public int ActiveUltimate { get => activeUltimate; set => activeUltimate = value; }
    /// <summary>Debug (BATTLESHIP_SKIP, bit mask): bits 0-15 skip ultimate layers, 60 bloom, 61 particles, 62 models, 63 backdrop.</summary>
    static readonly ulong SkipMask = ulong.TryParse(Environment.GetEnvironmentVariable("BATTLESHIP_SKIP"), out var sm) ? sm : 0UL;
    /// <summary>Layers of the active ultimate that have something to show this frame (bit i = layer i); the game clears the bits of layers whose strength is zero.</summary>
    ulong layerMask = ulong.MaxValue; public ulong LayerMask { get => layerMask; set => layerMask = value; }
    static bool Skip(int bit) => (SkipMask >> bit & 1UL) != 0;
    /// <summary>Set to a file path to dump the next presented frame as raw BGRA (works while the screen is locked).</summary>
    string? snapshotPath; public string? SnapshotPath { get => snapshotPath; set => snapshotPath = value; } Buffer snapBuf; DeviceMemory snapMem; ulong snapSize; void* snapPtr;
    /// <summary>Ultimate set drawn first in place of the ocean (planet / space backdrop), or -1.</summary>
    int activeBackdrop = -1; public int ActiveBackdrop { get => activeBackdrop; set => activeBackdrop = value; }
    /// <summary>Icon capture: skips the ocean and clears to chroma-key green so a model can be cut out of a screenshot.</summary>
    bool iconMode; public bool IconMode { get => iconMode; set => iconMode = value; }
    ShaderModule? ultVertex;

    /// <summary>Registers an ultimate as a list of SPIR-V layer modules; returns its id.</summary>
    public int AddUltimate(byte[] vertexSpirv, IReadOnlyList<byte[]> layers)
    {
        ultVertex ??= MakeModule(vertexSpirv);
        var mods = new ShaderModule[layers.Count]; var pipes = new Pipeline[layers.Count];
        for (int i = 0; i < layers.Count; i++) { mods[i] = MakeModule(layers[i]); pipes[i] = BuildPipeline(mods[i], false, true, true, ultVertex); }
        ultSets.Add((mods, pipes));
        return ultSets.Count - 1;
    }

    public int UltimateLayerCount(int id) => ultSets[id].Pipes.Length;

    /// <summary>Everything in the wave model that is the same for every pixel is evaluated here once per frame, so the shader only evaluates per-pixel data.</summary>
    static void SetOceanConstants(ref SceneGlobals g, float t)
    {
        static System.Numerics.Vector4 Oct(float ang, float freq, float speed, float t) => new(MathF.Cos(ang) * freq, MathF.Sin(ang) * freq, t * speed, t * speed * 0.6f);
        g.Oc0 = Oct(0.3f, 0.16f, 0.35f, t); g.Oc1 = Oct(1.1f, 0.34f, 0.55f, t); g.Oc2 = Oct(2.0f, 0.71f, 0.8f, t); g.Oc3 = Oct(2.9f, 1.45f, 1.2f, t); g.Oc4 = Oct(0.7f, 2.9f, 1.7f, t);
        var sun = System.Numerics.Vector3.Normalize(new(-0.45f, 0.75f, -0.5f));
        g.Oc5 = new(sun.X, sun.Y, sun.Z, t * 0.7f);
    }

    public void Draw(in SceneGlobals g, ReadOnlySpan<float> verts, ReadOnlySpan<float> ui) => Draw(g, verts, ui, default, default);

    public void Draw(in SceneGlobals g, ReadOnlySpan<float> verts, ReadOnlySpan<float> ui, ReadOnlySpan<ModelBatch> batches, ReadOnlySpan<float> instances)
    {
        var (w, h) = sizeProvider();
        if (w == 0 || h == 0) return;
        var fence = fences[frame];
        vk.WaitForFences(device, 1, &fence, true, ulong.MaxValue);
        uint idx;
        var r = kswap!.AcquireNextImage(device, swapchain, ulong.MaxValue, imgAvail[frame], default, &idx);
        if (r == Result.ErrorOutOfDateKhr) { Recreate(); return; }
        vk.ResetFences(device, 1, &fence);

        float scale = Math.Clamp(RenderScale, 0.4f, 1f);
        bool bloom = haveBloom && !IconMode && (BloomEnabled || scale < 0.999f);
        if (!bloom) scale = 1f;
        sceneExtent = new Extent2D(Math.Max(1u, (uint)(extent.Width * scale)), Math.Max(1u, (uint)(extent.Height * scale)));
        var gg = g; gg.Misc = new System.Numerics.Vector4(g.Misc.X, sceneExtent.Width, sceneExtent.Height, 0);
        gg.Post = new System.Numerics.Vector4(BloomEnabled ? 1f : 0f, scale, MathF.Max(1f, MathF.Floor(sceneExtent.Width / 4f)), MathF.Max(1f, MathF.Floor(sceneExtent.Height / 4f)));
        SetOceanConstants(ref gg, g.Misc.X); if (UseBakedSea(ActiveBackdrop >= 0)) SetBakedConstants(ref gg, g.Misc.X);
        { var shp = (System.Numerics.Vector4*)((byte*)&gg + 9 * 16); for (int i = 0; i < 16; i++) shp[i] = Shadows[i]; }
        *(SceneGlobals*)uboPtr[frame] = gg;
        int vcount = Math.Min(verts.Length / 9, MaxVerts);
        verts.Slice(0, vcount * 9).CopyTo(new Span<float>(vptr[frame], vcount * 9));
        int ucount = Math.Min(ui.Length / 12, MaxUi);
        ui.Slice(0, ucount * 12).CopyTo(new Span<float>(uiptr[frame], ucount * 12));
        if (HasModels && instances.Length > 0)
        {
            int icount = Math.Min(instances.Length / InstanceFloats, MaxInstances);
            instances.Slice(0, icount * InstanceFloats).CopyTo(new Span<float>(instPtr[frame], icount * InstanceFloats));
        }

        UploadParticles();
        var cmd = cmds[frame];
        vk.ResetCommandBuffer(cmd, 0);
        var bi = new CommandBufferBeginInfo { SType = StructureType.CommandBufferBeginInfo };
        vk.BeginCommandBuffer(cmd, &bi);
        var clears = stackalloc ClearValue[2]; clears[0] = new ClearValue { Color = IconMode ? new ClearColorValue(0, 1, 0, 1) : new ClearColorValue(0, 0, 0, 1) }; clears[1] = new ClearValue { DepthStencil = new ClearDepthStencilValue(1f, 0) };
        var vp = new Viewport(0, 0, sceneExtent.Width, sceneExtent.Height, 0, 1); var sc = new Rect2D(default, sceneExtent);
        var dvp = new Viewport(0, 0, extent.Width, extent.Height, 0, 1); var dsc = new Rect2D(default, extent);
        bool haveBackdrop = ActiveBackdrop >= 0 && ActiveBackdrop < ultSets.Count;
        bool oceanC = ComputeOcean && !IconMode && !haveBackdrop, backdropC = ComputeBackdrop && !IconMode && haveBackdrop;
        if (oceanC) { if (UseBakedSea(false)) RecordOceanCompute(cmd, bkP, bkSet[frame], bkLayout); else RecordOceanCompute(cmd, oCompP); } else if (backdropC) RecordOceanCompute(cmd, bCompP);
        var rbi = new RenderPassBeginInfo { SType = StructureType.RenderPassBeginInfo, RenderPass = bloom ? scenePass : pass, Framebuffer = bloom ? sceneFb : fbs[idx], RenderArea = new Rect2D(default, sceneExtent), ClearValueCount = 2, PClearValues = clears };
        vk.CmdBeginRenderPass(cmd, &rbi, SubpassContents.Inline);
        vk.CmdBindPipeline(cmd, PipelineBindPoint.Graphics, oceanC ? oBlitP : backdropC ? bBlitP : oceanPipeline);
        vk.CmdSetViewport(cmd, 0, 1, &vp); vk.CmdSetScissor(cmd, 0, 1, &sc);
        var set = sets[frame];
        if (oceanC || backdropC) { var s2o = stackalloc DescriptorSet[2]; s2o[0] = set; s2o[1] = oBSet[frame]; vk.CmdBindDescriptorSets(cmd, PipelineBindPoint.Graphics, layout, 0, 2, s2o, 0, null); }
        else vk.CmdBindDescriptorSets(cmd, PipelineBindPoint.Graphics, layout, 0, 1, &set, 0, null);
        if (backdropC) { if (!Skip(63)) vk.CmdDraw(cmd, 3, 1, 0, 0); }
        else if (haveBackdrop)
            foreach (var up in ultSets[ActiveBackdrop].Pipes) { vk.CmdBindPipeline(cmd, PipelineBindPoint.Graphics, up); vk.CmdDraw(cmd, 3, 1, 0, 0); }
        else if (!IconMode) vk.CmdDraw(cmd, 3, 1, 0, 0);
        if (vcount > 0) { vk.CmdBindPipeline(cmd, PipelineBindPoint.Graphics, shipPipeline); vk.CmdDraw(cmd, (uint)vcount, 1, 0, 0); }
        if (!Skip(62)) RecordModels(cmd, batches);
        if (!Skip(61)) RecordParticles(cmd);
        if (ActiveUltimate >= 0 && ActiveUltimate < ultSets.Count)
            { int li = 0; foreach (var up in ultSets[ActiveUltimate].Pipes) { if (!Skip(li) && (LayerMask >> li & 1UL) != 0) { vk.CmdBindPipeline(cmd, PipelineBindPoint.Graphics, up); vk.CmdDraw(cmd, 3, 1, 0, 0); } li++; } }
        if (bloom)
        {
            vk.CmdEndRenderPass(cmd);
            if (BloomEnabled && !Skip(60)) { if (ComputeBloom) RecordBloomCompute(cmd); else RecordBloom(cmd); }
            var fbi = new RenderPassBeginInfo { SType = StructureType.RenderPassBeginInfo, RenderPass = pass, Framebuffer = fbs[idx], RenderArea = new Rect2D(default, extent), ClearValueCount = 2, PClearValues = clears };
            vk.CmdBeginRenderPass(cmd, &fbi, SubpassContents.Inline);
            vk.CmdSetViewport(cmd, 0, 1, &dvp); vk.CmdSetScissor(cmd, 0, 1, &dsc);
            RecordComposite(cmd);
        }
        if (ucount > 0) { BindUiAtlas(cmd); vk.CmdBindPipeline(cmd, PipelineBindPoint.Graphics, uiPipeline); vk.CmdDraw(cmd, (uint)(ucount * 6), 1, 0, 0); }
        vk.CmdEndRenderPass(cmd);
        bool snap = SnapshotPath != null;
        if (snap)
        {
            if (snapBuf.Handle == 0 || snapSize != (ulong)extent.Width * extent.Height * 4) { snapSize = (ulong)extent.Width * extent.Height * 4; CreateHostBuffer(snapSize, BufferUsageFlags.TransferDstBit, out snapBuf, out snapMem, out var sp); snapPtr = sp; }
            var rng = new ImageSubresourceRange(ImageAspectFlags.ColorBit, 0, 1, 0, 1);
            var b1 = new ImageMemoryBarrier { SType = StructureType.ImageMemoryBarrier, OldLayout = ImageLayout.PresentSrcKhr, NewLayout = ImageLayout.TransferSrcOptimal, SrcAccessMask = AccessFlags.ColorAttachmentWriteBit, DstAccessMask = AccessFlags.TransferReadBit, SrcQueueFamilyIndex = Vk.QueueFamilyIgnored, DstQueueFamilyIndex = Vk.QueueFamilyIgnored, Image = images[idx], SubresourceRange = rng };
            vk.CmdPipelineBarrier(cmd, PipelineStageFlags.ColorAttachmentOutputBit, PipelineStageFlags.TransferBit, 0, 0, null, 0, null, 1, &b1);
            var reg = new BufferImageCopy { ImageSubresource = new ImageSubresourceLayers(ImageAspectFlags.ColorBit, 0, 0, 1), ImageExtent = new Extent3D(extent.Width, extent.Height, 1) };
            vk.CmdCopyImageToBuffer(cmd, images[idx], ImageLayout.TransferSrcOptimal, snapBuf, 1, &reg);
            var b2 = b1; b2.OldLayout = ImageLayout.TransferSrcOptimal; b2.NewLayout = ImageLayout.PresentSrcKhr; b2.SrcAccessMask = AccessFlags.TransferReadBit; b2.DstAccessMask = 0;
            vk.CmdPipelineBarrier(cmd, PipelineStageFlags.TransferBit, PipelineStageFlags.BottomOfPipeBit, 0, 0, null, 0, null, 1, &b2);
        }
        vk.EndCommandBuffer(cmd);

        var ia = imgAvail[frame]; var rd = renderDone[frame];
        var stage = PipelineStageFlags.ColorAttachmentOutputBit;
        var si = new SubmitInfo { SType = StructureType.SubmitInfo, WaitSemaphoreCount = 1, PWaitSemaphores = &ia, PWaitDstStageMask = &stage, CommandBufferCount = 1, PCommandBuffers = &cmd, SignalSemaphoreCount = 1, PSignalSemaphores = &rd };
        Check(vk.QueueSubmit(queue, 1, &si, fence), "vkQueueSubmit");
        if (snap)
        {
            vk.WaitForFences(device, 1, &fence, true, ulong.MaxValue);
            var raw = new byte[snapSize]; Marshal.Copy((IntPtr)snapPtr, raw, 0, raw.Length);
            File.WriteAllBytes(SnapshotPath!, raw); File.WriteAllText(SnapshotPath + ".txt", $"{extent.Width} {extent.Height} {(format == Format.B8G8R8A8Unorm ? "bgra" : "rgba")}");
            SnapshotPath = null;
        }
        var sw = swapchain;
        var pi = new PresentInfoKHR { SType = StructureType.PresentInfoKhr, WaitSemaphoreCount = 1, PWaitSemaphores = &rd, SwapchainCount = 1, PSwapchains = &sw, PImageIndices = &idx };
        var pr = kswap.QueuePresent(queue, &pi);
        if (pr == Result.ErrorOutOfDateKhr || pr == Result.SuboptimalKhr) Recreate();
        frame = (frame + 1) % Frames;
    }

    public void Dispose()
    {
        vk.DeviceWaitIdle(device);
        DisposeParticles();
        DisposeModels();
        foreach (var (ms, ps) in ultSets) { foreach (var p in ps) vk.DestroyPipeline(device, p, null); foreach (var m in ms) vk.DestroyShaderModule(device, m, null); }
        if (ultVertex is { } uv) vk.DestroyShaderModule(device, uv, null);
        for (int i = 0; i < Frames; i++)
        {
            vk.DestroySemaphore(device, imgAvail[i], null); vk.DestroySemaphore(device, renderDone[i], null); vk.DestroyFence(device, fences[i], null);
            vk.UnmapMemory(device, uboMem[i]); vk.DestroyBuffer(device, ubo[i], null); vk.FreeMemory(device, uboMem[i], null);
            vk.UnmapMemory(device, uimem[i]); vk.DestroyBuffer(device, uibuf[i], null); vk.FreeMemory(device, uimem[i], null);
            vk.UnmapMemory(device, vmem[i]); vk.DestroyBuffer(device, vbuf[i], null); vk.FreeMemory(device, vmem[i], null);
        }
        vk.DestroyDescriptorPool(device, pool, null); vk.DestroyCommandPool(device, cmdPool, null);
        vk.DestroyPipeline(device, oceanPipeline, null); vk.DestroyPipeline(device, shipPipeline, null); vk.DestroyPipeline(device, uiPipeline, null); vk.DestroyPipelineLayout(device, layout, null); vk.DestroyDescriptorSetLayout(device, dsl, null); if (!HasModels) { vk.DestroyDescriptorSetLayout(device, dslModel, null); vk.DestroyDescriptorPool(device, modelPool, null); vk.DestroySampler(device, texSampler, null); }
        vk.DestroyShaderModule(device, oceanModule, null); vk.DestroyShaderModule(device, shipModule, null); vk.DestroyShaderModule(device, uiModule, null);
        DisposeBloom();
        DestroySwapchain(); vk.DestroyRenderPass(device, pass, null);
        vk.DestroyDevice(device, null);
        destroySurface(instance.Handle, (IntPtr)surface.Handle);
        vk.DestroyInstance(instance, null);
    }
}
