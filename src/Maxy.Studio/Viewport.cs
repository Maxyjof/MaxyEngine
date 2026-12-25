using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using CubeRun;
using System.Numerics;

namespace Maxy.Studio;

// Orthographic diorama. Picking uses the inverse ground-plane transform.
sealed class Viewport : Control
{
    public Scene Scene = null!;
    public Run? Game;
    public int Selected;
    public double Time;
    public double Zoom = 1;
    public bool GridVisible = true;
    public Action<int>? Select;
    public Action<Vector2,bool>? Move;
    private Vector2 offset;
    private bool dragging;
    private double Unit => Math.Min(Bounds.Width/18.8,Bounds.Height/12.7)*Zoom;
    private Point P(double x,double z,double y=0) =>
        new(Bounds.Width*.5 + Unit*(x-.36*z),Bounds.Height*.51 + Unit*(.215*x+.67*z-.8*y));
    private Vector2 Ground(Point p)
    {
        var a=(p.X-Bounds.Width*.5)/Unit;
        var b=(p.Y-Bounds.Height*.51)/Unit;
        var z=(b-.215*a)/.7474;
        return new((float)(a+.36*z),(float)z);
    }

    public Viewport()
    {
        ClipToBounds=true;
        PointerPressed+=(_,e)=>{
            if(Game!=null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)return;
            var p=e.GetPosition(this);
            int hit=-1;
            double closest=Unit*.92;
            for(int i=0;i<Scene.Items.Length;i++){
                var a=Scene.Items[i];
                var center=P(a.X,a.Z,a.Kind switch{"Goal"=>0,"Gem"=>.95,"Wall"=>.67,_=>.36});
                double d=double.Hypot(center.X-p.X,center.Y-p.Y);
                if(d<closest){hit=i;closest=d;}
            }
            if(hit<0)return;
            Select?.Invoke(hit);
            dragging=true;
            offset=Scene.Items[hit].Position-Ground(p);
            e.Pointer.Capture(this);
        };
        PointerMoved+=(_,e)=>{
            if(dragging && Game==null)Move?.Invoke(Ground(e.GetPosition(this))+offset,false);
        };
        PointerReleased+=(_,e)=>{
            if(dragging && Game==null)Move?.Invoke(Scene.Items[Selected].Position,true);
            dragging=false;
            e.Pointer.Capture(null);
        };
        PointerCaptureLost+=(_,_)=>{
            if(dragging && Game==null)Move?.Invoke(Scene.Items[Selected].Position,true);
            dragging=false;
        };
    }

    static readonly Dictionary<string,IBrush> colors=new();
    static IBrush B(string c)=>colors.TryGetValue(c,out var b)?b:colors[c]=new SolidColorBrush(Color.Parse("#"+c));
    public override void Render(DrawingContext c)
    {
        double u=Unit;
        c.FillRectangle(B("101520"),new Rect(Bounds.Size));
        void Line(Point a, Point b,string color,double w=1)=>c.DrawLine(new Pen(B(color),w),a,b);
        void Poly(string color,params Point[] points){
            var path=new StreamGeometry();
            using(var g=path.Open()){
                g.BeginFigure(points[0],true);
                for(int i=1;i<points.Length;i++)g.LineTo(points[i]);
                g.EndFigure(true);
            }
            c.DrawGeometry(B(color),null,path);
        }
        void Tile(double x,double z,double a,double b,double h,string color)=>
            Poly(color,P(x-a,z-b,h),P(x+a,z-b,h),P(x+a,z+b,h),P(x-a,z+b,h));
        void Box(double x,double z,double a,double b,double y,double h,string top,string front,string side){
            Poly(front,P(x-a,z+b,y),P(x+a,z+b,y),P(x+a,z+b,h),P(x-a,z+b,h));
            Poly(side,P(x+a,z-b,y),P(x+a,z+b,y),P(x+a,z+b,h),P(x+a,z-b,h));
            Tile(x,z,a,b,h,top);
        }
        void Ring(Point p,double r,string color,double w)=>c.DrawEllipse(null,new Pen(B(color),w),p,r*u,r*u*.7);
        void Halo(Point p,string color){
            for(int i=1;i<=6;i++)c.DrawEllipse(B("0D"+color),null,p,u*.19*i,u*.19*i);
        }
        for(int i=-24;i<=24;i++){
            Line(P(i,-26),P(i,26),"192230");
            Line(P(-26,i),P(26,i),"192230");
        }
        // Suspended energy platform with a layered perimeter.
        Tile(0,0,7.3,5.3,-.92,"090F19");
        Box(0,0,6.93,4.93,-.8,-.47,"293A54","182439","0D192C");
        Box(0,0,7,5,-.48,-.4,"53F3D4","30B5B2","238C98");
        Box(0,0,7,5,-.4,0,"30435E","213049","172338");
        if(GridVisible)
            for(int i=-7;i<=7;i++){
                Line(P(i,-5),P(i,5),"415571");
                if(Math.Abs(i)<=5)Line(P(-7,i),P(7,i),"415571");
            }
        foreach(int s in new[]{-1,1}){
            Line(P(-7,s*5),P(7,s*5),"7595B2",1.5);
            Line(P(s*7,-5),P(s*7,5),"7595B2",1.5);
            for(int j=-1;j<=1;j++){
                Tile(j*.28,s*4.85,.085,.05,0,"80EBDF");
                Tile(s*6.84,j*.28,.05,.085,0,"80EBDF");
            }
        }
        var goal=Scene.Items.Single(a=>a.Kind=="Goal");
        bool unlocked=Game?.Collected.Count==3;
        string portal=unlocked?"52FFC3":"B9A1FF";
        var center=P(goal.X,goal.Z);
        Halo(center,portal);
        Ring(center,.86,portal,3);
        Ring(center,.66,portal,1);
        for(int i=0;i<6;i++){
            double t=i*Math.PI/3+Time*.8;
            var p=P(goal.X+.77*Math.Cos(t),goal.Z+.77*Math.Sin(t),unlocked?.4+.36*Math.Cos(i+Time*4):.12);
            c.DrawEllipse(B(portal),null,p,3,3);
        }
        Vector2 Pos(Item a) => a.Kind=="Player"?Game?.Position??a.Position:a.Position;
        foreach(var item in Scene.Items.OrderBy(a=>Pos(a).Y+.32*Pos(a).X)){
            if(Game?.Collected.Contains(item)==true)continue;
            var pos=Pos(item);
            double x=pos.X,z=pos.Y;
            if(Game==null && Scene.Items[Selected]==item){
                double r=item.Kind=="Goal"?1.05:.75;
                foreach(int s in new[]{1,-1}){
                    Line(P(x-r,z+s*r),P(x+r,z+s*r),"76FCE1",2);
                    Line(P(x+s*r,z-r),P(x+s*r,z+r),"76FCE1",2);
                }
            }
            if(item.Kind=="Wall"){
                Tile(x+.18,z+.19,.65,.65,0,"66223447");
                Box(x,z,.57,.57,0,1.25,"7289A6","465B76","253957");
                Tile(x,z,.48,.48,1.25,"566E8B");
                for(int j=-1;j<=1;j++)Tile(x,z+j*.22,.28,.052,1.25,"8BA1B9");
                Box(x,z,.58,.58,.12,.18,"222F47","243452","1B2940");
            }
            if(item.Kind=="Player"){
                Tile(x+.12,z+.14,.42,.42,0,"88233348");
                Halo(P(x,z,.36),"37FFE5");
                Box(x,z,.36,.36,0,.72,"FFFFFF","C0E2EB","749FB8");
                Tile(x,z,.18,.18,.73,"1FC7BA");
                foreach(int s in new[]{-1,1})
                    Line(P(x+s*.135,z+.362,.28),P(x+s*.135,z+.362,.48),"153248",u*.09);
            }
            if(item.Kind=="Gem"){
                double h=1.04+.12*Math.Sin(Time*3+x);
                Ring(P(x,z),.36,"FFC76B",1.4);
                Halo(P(x,z,h),"FFB12B");
                var top=P(x,z,h+.56);
                var low=P(x,z,h-.49);
                for(int i=0;i<4;i++){
                    double a=Time*1.6+x+i*Math.PI/2;
                    var p=P(x+.36*Math.Cos(a),z+.36*Math.Sin(a),h);
                    var q=P(x-.36*Math.Sin(a),z+.36*Math.Cos(a),h);
                    if(p.X<q.X)continue;
                    Poly(i%2==0?"FFF1A1":"FFCE51",p,q,top);
                    Poly(i%2==0?"FFB32B":"E98228",p,q,low);
                }
            }
        }
    }
}
