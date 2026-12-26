using System.Numerics;
using Maxy.Rendering;
using static System.MathF;

namespace Maxy.Samples;

public static class SculptureGallery
{
    // Each contiguous 8x8 tile is a 128-triangle page. Evaluate shared points
    // once, so seams between pages are not artifacts of different rounding.
    public static Vertex[] Create(bool single = false)
    {
        var mesh = new List<Vertex>(single ? 80_000 : 1_200_000);
        void Grid(int columns, int rows, Func<float,float,Vertex> point)
        {
            var samples = new Vertex[rows+1,columns+1];
            for (int y=0; y<=rows; ++y)
            for (int x=0; x<=columns; ++x)
                samples[y,x] = point((float)x/columns,(float)y/rows);
            for (int top=0; top<rows; top+=8)
            for (int left=0; left<columns; left+=8)
            for (int y=top; y<top+8; ++y)
            for (int x=left; x<left+8; ++x)
            {
                var a=samples[y,x]; var b=samples[y,x+1];
                var c=samples[y+1,x+1]; var d=samples[y+1,x];
                mesh.Add(a); mesh.Add(b); mesh.Add(c);
                mesh.Add(a); mesh.Add(c); mesh.Add(d);
            }
        }
        static float Span(float u)
        {
            float x=2*u-1;
            return 13*x+30*x*x*x*x*x*x*x;
        }
        if (!single) Grid(256,256,(u,v) =>
        {
            float x=Span(u), z=Span(v);
            float a=2.2f*x+.7f*z, b=3.1f*z-.6f*x;
            float h=.02f*Sin(a)+.014f*Cos(b);
            Vector3 n=new(-.044f*Cos(a)-.0084f*Sin(b),1,-.014f*Cos(a)+.0434f*Sin(b));
            float r=Vector2.Distance(new(x,z),new(5*Clamp(Round(x/5)),5*Clamp(Round(z/5))));
            var tint=Vector3.Lerp(new(.032f,.14f,.20f),new(.18f,.53f,.55f),Exp(-.003f*(x*x+z*z)));
            return new(new(x,h,z),tint*(1-.85f*Exp(-.38f*r*r)),.24f,.32f,Vector3.Normalize(n));
        });
        static float Clamp(float x) => Math.Clamp(x,-1,1);

        Vector3[] palette = [new(.94f,.23f,.09f),new(.08f,.52f,.54f),new(.95f,.62f,.24f)];
        Vector3 gold = new(.97f,.61f,.21f);
        for (int row=-1; row<=1; ++row)
        for (int col=-1; col<=1; ++col)
        {
            if (single && (col != 0 || row != 0)) continue;
            Vector3 origin = new(col*5,0,row*5);
            float rotation=(col-row+1)*.48f;
            Vector3 tint = palette[(col+2*row+4)%3];
            Grid(96,16,(u,v) =>
            {
                float a=Tau*u, b=Tau*v;
                Vector3 radial=new(Cos(a),0,Sin(a));
                Vector3 p=origin+radial*(1.05f+.64f*Cos(b))+Vector3.UnitY*(.12f+.16f*Sin(b));
                return new(p,new(.14f,.18f,.22f),.5f,.38f,
                    Vector3.Normalize(radial*Cos(b)+4*Vector3.UnitY*Sin(b)));
            });
            Grid(96,8,(u,v) =>
            {
                Vector3 radial=new(Cos(Tau*u),0,Sin(Tau*u));
                Vector3 n=radial*Cos(Tau*v)+Vector3.UnitY*Sin(Tau*v);
                return new(origin+1.62f*radial+.20f*Vector3.UnitY+.035f*n,gold,.8f,.25f,n);
            });
            var center = origin + 2.03f*Vector3.UnitY;
            Vector3 Curve(float t)
            {
                float r=1.09f+.41f*Cos(3*t);
                return new(r*Cos(2*t+rotation),r*Sin(2*t+rotation),.5f*Sin(3*t));
            }
            Grid(160,56,(u,v) =>
            {
                float a=Tau*u,b=Tau*v;
                Vector3 tangent=Vector3.Normalize(Curve(a+.001f)-Curve(a-.001f));
                Vector3 across=Vector3.Normalize(Vector3.Cross(tangent,Vector3.UnitZ));
                Vector3 n=across*Cos(b)+Vector3.Cross(tangent,across)*Sin(b);
                float stripe=.5f+.5f*Cos(9*a+2*b);
                var albedo = Vector3.Lerp(tint*.62f,tint,stripe);
                return new(center+Curve(a)+.255f*n,albedo,.28f,.27f,n);
            });
            Grid(64,32,(u,v) =>
            {
                float a=Tau*u,b=PI*(v-.5f);
                Vector3 n=new(Cos(a)*Cos(b),Sin(b),Sin(a)*Cos(b));
                return new(center+.34f*n,gold,.9f,.2f,n);
            });
        }
        return mesh.ToArray();
    }
}
