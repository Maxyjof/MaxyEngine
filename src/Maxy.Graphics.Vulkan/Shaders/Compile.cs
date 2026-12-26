#:package Silk.NET.Shaderc@2.23.0
#:property AllowUnsafeBlocks=true
using Silk.NET.Shaderc;
using System.Text;

unsafe {
    using var api=Shaderc.GetApi();
    var compiler=api.CompilerInitialize();
    try {
        foreach(var file in new[]{"sky.vert","sky.frag","probe.comp","screen.comp","denoise.comp","compose.comp","world.frag","world.vert","shadow.vert","grid.vert","grid.frag"}) {
            var source=File.ReadAllText(file).Replace("#include \"environment.glsl\"", File.ReadAllText("environment.glsl"));
            var kind=file.EndsWith(".comp")?ShaderKind.ComputeShader:file.EndsWith(".vert")?ShaderKind.VertexShader:ShaderKind.FragmentShader;
            var result=api.CompileIntoSpv(compiler,source,(nuint)Encoding.UTF8.GetByteCount(source),kind,file,"main",null);
            try {
                if(api.ResultGetNumErrors(result)>0)throw new InvalidOperationException(api.ResultGetErrorMessageS(result));
                File.WriteAllBytes(file+".spv",new ReadOnlySpan<byte>(api.ResultGetBytes(result),(int)api.ResultGetLength(result)));
            } finally {api.ResultRelease(result);}
        }
    } finally {api.CompilerRelease(compiler);}
}
