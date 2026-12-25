using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using Silk.NET.Core.Native;
using Silk.NET.Direct3D11;
using Silk.NET.DXGI;
using Stride.Graphics;
using Viewport = Silk.NET.Direct3D11.Viewport;
using Format = Silk.NET.DXGI.Format;
using Usage = Silk.NET.Direct3D11.Usage;
using Map = Silk.NET.Direct3D11.Map;

namespace Maxy.Rendering;

public readonly record struct Vertex(Vector3 Position, Vector3 Color);

// The Stride device owns D3D11. This offscreen pass doesn't need a second game window.
public unsafe sealed class Renderer : IDisposable
{
    readonly GraphicsDevice device = GraphicsDevice.New(DeviceCreationFlags.None, GraphicsProfile.Level_11_0);
    public string Adapter => device.Adapter.Description;
    ID3D11Device* D => device.NativeDevice.Handle;
    ID3D11DeviceContext* ctx;
    ID3D11VertexShader* vs;
    ID3D11PixelShader* ps;
    ID3D11PixelShader* shadowPS;
    ID3D11InputLayout* layout;
    ID3D11Buffer* vertices;
    ID3D11Buffer* constants;
    ID3D11Texture2D* staging;
    ID3D11RasterizerState* raster;
    ID3D11RenderTargetView* target;
    ID3D11RenderTargetView* shadow;
    ID3D11ShaderResourceView* lightMap;
    ID3D11DepthStencilView* depth;
    ID3D11DepthStencilView* shadowDepth;
    int width, height;
    const int Capacity = 300000;
    const string Code = """
    cbuffer Camera:register(b0) {row_major float4x4 vp; row_major float4x4 sun; float4 info;};
    Texture2D<float> light : register(t0);
    struct Pixel {float4 p:SV_Position;float3 c:COLOR;float3 w:TEXCOORD0;float4 l:TEXCOORD1;};
    Pixel VS(float3 p:POSITION,float3 c:COLOR){
        Pixel v;
        v.p=mul(float4(p,1),vp);v.c=c;v.w=p;v.l=mul(float4(p,1),sun);
        return v;
    }
    float Shadow(Pixel v):SV_Target {return v.p.z;}
    float4 PS(Pixel v):SV_Target{
        float3 c=v.c;
        float3 n=normalize(cross(ddy(v.w),ddx(v.w)));
        if(n.y<-.01)n=-n;
        float diff=saturate(dot(n,normalize(float3(-.6,1,-.38))));
        float2 uv=v.l.xy*float2(.5,-.5)+.5;
        float ao=1;
        if(all(uv>0.002)&&all(uv<.998)&&v.l.z<1){
            float sum=0;
            [unroll]for(int i=-1;i<=1;i++)[unroll]for(int j=-1;j<=1;j++)
                sum+=(light.Load(int3(int2(uv*1536)+int2(i,j),0))+.0015<v.l.z);
            ao=1-sum*.095;
        }
        float3 lit=c*(float3(.56,.64,.78)+float3(.61,.49,.32)*diff*ao);
        if(c.r>1.01)lit=c*.86;
        if(info.z>0 && abs(v.w.y)<.001 && n.y>.99){
            float2 g=abs(frac(v.w.xz-.5)-.5)/max(fwidth(v.w.xz),.0001);
            lit=lerp(lit,float3(.96,1,.95),.39*(1-saturate(min(g.x,g.y))));
        }
        float fog=saturate((v.p.w-info.y-6)/28);
        fog=max(fog,saturate((-v.w.y-2.4)/6));
        return float4(lerp(lit,float3(.7,.82,.91),fog*.96),1);
    }
    """;
    [DllImport("d3dcompiler_47.dll")]
    static extern int D3DCompile(byte* code, nuint length, nint filename, nint defines, nint include,
        string entry, string profile, uint flags, uint flags2, ID3D10Blob** output, ID3D10Blob** errors);
    static void Check(int hr) => Marshal.ThrowExceptionForHR(hr);
    static ID3D10Blob* Compile(string name, string profile)
    {
        ID3D10Blob* blob = null; ID3D10Blob* error = null;
        var bytes = Encoding.UTF8.GetBytes(Code);
        try
        {
            fixed (byte* b = bytes)
                if (D3DCompile(b, (nuint)bytes.Length, 0, 0, 0, name, profile, 0, 0, &blob, &error) < 0)
                    throw new InvalidOperationException(error == null ? name : Marshal.PtrToStringAnsi((nint)error->GetBufferPointer()));
            return blob;
        }
        finally { if (error != null) error->Release(); }
    }
    ID3D11Buffer* Buffer(uint size, uint kind)
    {
        var desc = new BufferDesc { ByteWidth = size, Usage = Usage.Dynamic, BindFlags = kind, CPUAccessFlags = 0x10000 };
        ID3D11Buffer* ptr;
        Check(D->CreateBuffer(&desc, null, &ptr));
        return ptr;
    }
    public Renderer()
    {
        ID3D11DeviceContext* c; D->GetImmediateContext(&c); ctx = c;
        var v = Compile("VS", "vs_5_0"); var p = Compile("PS", "ps_5_0"); var q = Compile("Shadow", "ps_5_0");
        try
        {
            ID3D11VertexShader* vertex; ID3D11PixelShader* pixel; ID3D11InputLayout* input;
            Check(D->CreateVertexShader(v->GetBufferPointer(), v->GetBufferSize(), null, &vertex)); vs = vertex;
            Check(D->CreatePixelShader(p->GetBufferPointer(), p->GetBufferSize(), null, &pixel)); ps = pixel;
            Check(D->CreatePixelShader(q->GetBufferPointer(), q->GetBufferSize(), null, &pixel)); shadowPS = pixel;
            fixed (byte* pos = "POSITION\0"u8, col = "COLOR\0"u8)
            {
                var fields = stackalloc InputElementDesc[2];
                fields[0] = new() { SemanticName = pos, Format = (Format)6 };
                fields[1] = new() { SemanticName = col, Format = (Format)6, AlignedByteOffset = 12 };
                Check(D->CreateInputLayout(fields, 2, v->GetBufferPointer(), v->GetBufferSize(), &input)); layout = input;
            }
        }
        finally { v->Release(); p->Release(); q->Release(); }
        vertices = Buffer(Capacity * (uint)sizeof(Vertex), 1); constants = Buffer(144, 4);
        var rd = new RasterizerDesc { FillMode = (Silk.NET.Direct3D11.FillMode)3, CullMode = (Silk.NET.Direct3D11.CullMode)1, DepthClipEnable = true };
        ID3D11RasterizerState* state; Check(D->CreateRasterizerState(&rd, &state)); raster = state;
        shadow = Target(1536, 1536, true); shadowDepth = Depth(1536, 1536);
    }

    ID3D11Texture2D* Tex(int w, int h, int format, uint flags)
    {
        var desc = new Texture2DDesc
        {
            Width = (uint)w,
            Height = (uint)h,
            Format = (Format)format,
            ArraySize = 1,
            MipLevels = 1,
            BindFlags = flags,
            SampleDesc = new() { Count = 1 }
        };
        if (flags == 0) { desc.Usage = Usage.Staging; desc.CPUAccessFlags = 0x20000; }
        ID3D11Texture2D* tex;
        Check(D->CreateTexture2D(&desc, null, &tex)); return tex;
    }
    ID3D11RenderTargetView* Target(int w, int h, bool light)
    {
        var t = Tex(w, h, light ? 41 : 87, light ? 40u : 32u);
        ID3D11RenderTargetView* result;
        Check(D->CreateRenderTargetView((ID3D11Resource*)t, null, &result));
        if (light)
        {
            ID3D11ShaderResourceView* map;
            Check(D->CreateShaderResourceView((ID3D11Resource*)t, null, &map)); lightMap = map;
        }
        t->Release(); return result;
    }
    ID3D11DepthStencilView* Depth(int w, int h)
    {
        var t = Tex(w, h, 45, 64);
        ID3D11DepthStencilView* result; Check(D->CreateDepthStencilView((ID3D11Resource*)t, null, &result));
        t->Release(); return result;
    }
    void Upload(ID3D11Buffer* b, void* src, int length)
    {
        MappedSubresource data;
        Check(ctx->Map((ID3D11Resource*)b, 0, Map.WriteDiscard, 0, &data));
        System.Buffer.MemoryCopy(src, data.PData, length, length);
        ctx->Unmap((ID3D11Resource*)b, 0);
    }

    public void Draw(ReadOnlySpan<Vertex> mesh, Matrix4x4 camera, float distance, bool grid, int w, int h, nint dest, int pitch)
    {
        if (mesh.Length > Capacity) throw new InvalidOperationException("Mesh capacity");
        if (w != width || h != height)
        {
            ReleaseFrame();
            target = Target(w, h, false); depth = Depth(w, h); staging = Tex(w, h, 87, 0); width = w; height = h;
        }
        fixed (Vertex* src = mesh) Upload(vertices, src, mesh.Length * sizeof(Vertex));
        var sun = Matrix4x4.CreateLookAt(new(-12, 20, -7.6f), default, Vector3.UnitY) * Matrix4x4.CreateOrthographic(24, 24, .1f, 60);
        var cb = constants; var vb = vertices; uint stride = 24, offset = 0;
        ctx->IASetInputLayout(layout); ctx->IASetPrimitiveTopology((D3DPrimitiveTopology)4);
        ctx->IASetVertexBuffers(0, 1, &vb, &stride, &offset); ctx->RSSetState(raster);
        ctx->VSSetShader(vs, null, 0); ctx->VSSetConstantBuffers(0, 1, &cb); ctx->PSSetConstantBuffers(0, 1, &cb);
        var count = (uint)mesh.Length;
        void Pass(bool light)
        {
            var vp = new Viewport { Width = light ? 1536 : w, Height = light ? 1536 : h, MaxDepth = 1 };
            var rt = light ? shadow : target; var ds = light ? shadowDepth : depth;
            ID3D11ShaderResourceView* map = light ? null : lightMap;
            if (light) ctx->PSSetShaderResources(0, 1, &map);
            ctx->OMSetRenderTargets(1, &rt, ds);
            if (!light) ctx->PSSetShaderResources(0, 1, &map);
            ctx->RSSetViewports(1, &vp);
            var clear = light ? Vector4.One : distance < 0 ? new Vector4(.155f, .17f, .21f, 1) : new Vector4(.70f, .82f, .91f, 1);
            ctx->ClearRenderTargetView(rt, (float*)&clear);
            ctx->ClearDepthStencilView(ds, 1, 1, 0);
            var matrices = stackalloc Matrix4x4[3]; matrices[0] = light ? sun : camera; matrices[1] = sun;
            *(Vector4*)(matrices + 2) = new(0, MathF.Abs(distance), grid ? 1 : 0, 0);
            Upload(constants, matrices, 144);
            ctx->PSSetShader(light ? shadowPS : ps, null, 0);
            ctx->Draw(count, 0);
        }
        Pass(true); Pass(false);
        ID3D11Resource* image; target->GetResource(&image);
        ctx->CopyResource((ID3D11Resource*)staging, image); image->Release();
        MappedSubresource m; Check(ctx->Map((ID3D11Resource*)staging, 0, Map.Read, 0, &m));
        for (int y = 0; y < h; y++) System.Buffer.MemoryCopy((byte*)m.PData + y * m.RowPitch, (byte*)dest + y * pitch, pitch, w * 4);
        ctx->Unmap((ID3D11Resource*)staging, 0);
    }
    void ReleaseFrame() { if (target != null) { target->Release(); staging->Release(); depth->Release(); target = null; } }
    public void Dispose()
    {
        ctx->ClearState(); ReleaseFrame(); shadow->Release(); shadowDepth->Release(); lightMap->Release();
        vs->Release(); ps->Release(); shadowPS->Release(); raster->Release(); layout->Release();
        constants->Release(); vertices->Release(); ctx->Release(); device.Dispose();
    }
}
