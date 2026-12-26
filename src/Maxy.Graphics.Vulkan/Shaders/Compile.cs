#:package Silk.NET.Shaderc@2.23.0
#:property AllowUnsafeBlocks=true
using Silk.NET.Shaderc;
using System.Text;

unsafe {
    using var api=Shaderc.GetApi();
    var compiler=api.CompilerInitialize();
    try {
        foreach(var file in new[]{"ui.comp","geometry.comp","inspect.vert","inspect.frag","sky.vert","sky.frag","probe.comp","screen.comp","denoise.comp","compose.comp","world.frag","software.frag","hardware.frag","world.vert","shadow.vert","grid.vert","grid.frag"}) {
            if (args.Length > 0 && !args.Contains(file)) continue;
            bool hardware=file=="hardware.frag", software=file=="software.frag";
            var source=File.ReadAllText(hardware||software?"world.frag":file);
            if(hardware||software)
                source=source.Replace("#version 450","#version 460\n#define "+(hardware?"HARDWARE":"SOFTWARE"));
            foreach(var include in new[]{"environment","pbr","reflection","bvh"})
                source=source.Replace($"#include \"{include}.glsl\"",File.ReadAllText(include+".glsl"));
            var kind=file.EndsWith(".comp")?ShaderKind.ComputeShader:file.EndsWith(".vert")?ShaderKind.VertexShader:ShaderKind.FragmentShader;
            var options=api.CompileOptionsInitialize();
            if(hardware) api.CompileOptionsSetTargetEnv(options,TargetEnv.Vulkan,(1u<<22)|(2u<<12));
            var result=api.CompileIntoSpv(compiler,source,(nuint)Encoding.UTF8.GetByteCount(source),kind,file,"main",options);
            api.CompileOptionsRelease(options);
            try {
                if(api.ResultGetNumErrors(result)>0)throw new InvalidOperationException(api.ResultGetErrorMessageS(result));
                File.WriteAllBytes(file+".spv",new ReadOnlySpan<byte>(api.ResultGetBytes(result),(int)api.ResultGetLength(result)));
            } finally {api.ResultRelease(result);}
        }
    } finally {api.CompilerRelease(compiler);}
}
