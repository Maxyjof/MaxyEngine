using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Input;
using Avalonia.Threading;
using CubeRun;
using Maxy.Physics3D;
using System.Diagnostics;
using System.Numerics;

namespace Maxy.Studio;

sealed class Studio : Window
{
    const string Mint="58E6C0",White="E4EAF5",Gray="95A5BB",PanelColor="191F2B",Dark="10141D";
    static SolidColorBrush Ink(string hex)=>new(Color.Parse("#"+hex));
    static TextBlock Label(string text,string color=White,double size=13,bool bold=false)=>new(){
        Text=text,Foreground=Ink(color),FontSize=size,FontWeight=bold?FontWeight.Bold:FontWeight.Normal,
        VerticalAlignment=VerticalAlignment.Center};
    static StackPanel Row(double gap=8)=>new(){Orientation=Orientation.Horizontal,Spacing=gap,VerticalAlignment=VerticalAlignment.Center};
    static Border Box(Control child,string color=PanelColor,double pad=12,double radius=0)=>new(){
        Child=child,Background=Ink(color),Padding=new Thickness(pad),CornerRadius=new CornerRadius(radius)};
    static Button Btn(string text,Action action,bool accent=false){
        var b=new Button{Content=text,Background=Ink(accent?Mint:"272F3F"),Foreground=Ink(accent?Dark:White),
            Padding=new Thickness(12,7),FontSize=13,CornerRadius=new CornerRadius(5),Focusable=false,
            HorizontalContentAlignment=HorizontalAlignment.Center,VerticalContentAlignment=VerticalAlignment.Center};
        b.Click+=(_,_)=>action();
        return b;
    }
    static void Put(Grid g,Control c,int col,int row=0){Grid.SetColumn(c,col);Grid.SetRow(c,row);g.Children.Add(c);}
    readonly PhysicsHost host=new();
    readonly Viewport view;
    readonly StackPanel list=new(){Spacing=5}, inspector=new(){Spacing=12};
    readonly TextBlock status=Label("就绪   ·   拖动场景中的物体来调整位置",Mint);
    readonly TextBlock hud=Label("",White,15,true),hint=Label("",White,13);
    readonly TextBlock banner=Label("",Mint,23,true);
    readonly Button play,pause,stop,undo,redo,save,export;
    readonly HashSet<Key> keys=[];
    readonly Stack<Scene> history=new(),future=new();
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromMilliseconds(16)};
    readonly Stopwatch clock=Stopwatch.StartNew();
    Scene? beforeDrag;
    Scene saved;
    bool paused;
    double last,accum;
    readonly bool player=Program.Standalone;
    public Studio(Scene scene)
    {
        saved=scene;
        FontFamily=new FontFamily("Microsoft YaHei UI");
        Title=player?"Cube Run  /  Maxy":"Maxy Engine    •    Cube Run    /    Main.scene";
        Width=player?1060:1390;Height=player?760:860;MinWidth=player?660:1080;MinHeight=650;
        WindowStartupLocation=WindowStartupLocation.CenterScreen;
        Background=Ink(Dark);
        view=new(){Scene=scene,Select=Select,Move=Drag};
        var screen=new Grid();
        screen.Children.Add(view);
        void Overlay(Control c,VerticalAlignment v){
            var b=Box(c,"E51A2332",12,8);
            b.HorizontalAlignment=HorizontalAlignment.Center;b.VerticalAlignment=v;b.Margin=new Thickness(14);
            screen.Children.Add(b);
            if(c==banner)win=b;
        }
        Overlay(hud,VerticalAlignment.Top);
        Overlay(hint,VerticalAlignment.Bottom);
        Overlay(banner,VerticalAlignment.Center);
        play=Btn("▶  试玩",Start,true);
        pause=Btn("暂停",Pause);stop=Btn("■  停止",Stop);
        undo=Btn("撤销",()=>Restore(history,future));redo=Btn("重做",()=>Restore(future,history));
        save=Btn("保存",Save);export=Btn("打包游戏",Export);
        if(player)Content=screen;
        else{
            var root=new Grid{RowDefinitions=new("58,*,38")};
            var top=new Grid{ColumnDefinitions=new("*,Auto,*")};
            var brand=Row(14);
            brand.Children.Add(Label("M  /  MAXY",Mint,17,true));
            brand.Children.Add(Label("Cube Run   /   Main",White,14));
            var transport=Row();transport.Children.Add(play);transport.Children.Add(pause);transport.Children.Add(stop);
            var actions=Row(5);actions.HorizontalAlignment=HorizontalAlignment.Right;
            foreach(var b in new[]{undo,redo,save,export})actions.Children.Add(b);
            Put(top,brand,0);Put(top,transport,1);Put(top,actions,2);
            Put(root,Box(top,PanelColor,10),0);
            var main=new Grid{ColumnDefinitions=new("212,*,250"),Margin=new Thickness(0,2)};
            var left=new Grid{RowDefinitions=new("*,Auto")};
            Put(left,new ScrollViewer{Content=list},0);
            var project=new StackPanel{Spacing=10};
            project.Children.Add(Label("项目    /    CUBE RUN",Gray,12,true));
            project.Children.Add(Label("◇    Main.scene",White,14));
            var reload=Btn("重载场景",()=>{
                if(view.Game!=null){status.Text="请先停止试玩";return;}
                try{
                    var sceneOnDisk=Scene.Load(Program.FilePath);
                    Commit(sceneOnDisk);saved=sceneOnDisk;Sync();
                    status.Text="已重载 Main.scene    ·    Ctrl + Z 可撤销";
                }catch(Exception ex){status.Text=ex.Message;}
            });
            project.Children.Add(reload);
            project.Children.Add(Btn("打开项目目录",()=>Open(Program.Root)));
            Put(left,Box(project,"202837",12,6),0,1);
            Put(main,Box(left),0);
            var middle=new Grid{RowDefinitions=new("46,*")};
            var bar=new Grid{ColumnDefinitions=new("*,Auto")};
            Put(bar,Label("   场景视口    /    正交",Gray,13),0);
            var tools=Row(5);
            tools.Children.Add(Btn("网格",()=>view.GridVisible=!view.GridVisible));
            tools.Children.Add(Btn("−",()=>view.Zoom=Math.Max(.65,view.Zoom-.1)));
            tools.Children.Add(Btn("复位",()=>view.Zoom=1));
            tools.Children.Add(Btn("+",()=>view.Zoom=Math.Min(1.5,view.Zoom+.1)));
            Put(bar,tools,1);Put(middle,Box(bar,"141A25",5),0);Put(middle,screen,0,1);
            Put(main,middle,1);Put(main,Box(new ScrollViewer{Content=inspector}),2);
            Put(root,main,0,1);
            var footer=new Grid{ColumnDefinitions=new("*,Auto")};
            Put(footer,status,0);Put(footer,Label("JOLT 3D     •     60 Hz     /     MAXY  0.1",Gray,12),1);
            Put(root,Box(footer,PanelColor,8),0,2);
            Content=root;
        }
        Select(0);
        if(player)Start();
        Deactivated+=(_,_)=>{keys.Clear();if(view.Game is {Won:false})paused=true;Sync();};
        KeyDown+=(_,e)=>{
            if(!keys.Add(e.Key))return;
            if(view.Game!=null){
                if(e.Key==Key.R)Start();
                if(e.Key==Key.Escape)Stop();
                if(e.Key==Key.Space)Pause();
            }else if(e.Key==Key.F5)Start();
            else if(e.KeyModifiers.HasFlag(KeyModifiers.Control)){
                if(e.Key==Key.S)Save();
                if(e.Key==Key.Z)Restore(history,future);
                if(e.Key==Key.Y)Restore(future,history);
            }
        };
        KeyUp+=(_,e)=>keys.Remove(e.Key);
        Closed+=(_,_)=>{timer.Stop();view.Game?.Dispose();host.Dispose();};
        timer.Tick+=(_,_)=>Frame();
        Opened+=(_,_)=>{timer.Start();if(Program.Args.Contains("--verify"))Verify();};
    }

    Border win=null!;
    void Select(int index)
    {
        view.Selected=index;
        list.Children.Clear();inspector.Children.Clear();
        list.Children.Add(Label("场景层级     /     08",Gray,12,true));
        list.Children.Add(Label("⌄   Main",White,15,true));
        for(int n=0;n<view.Scene.Items.Length;n++){
            int id=n;
            var a=view.Scene.Items[n];
            var b=Btn((a.Kind switch{"Gem"=>"◆","Goal"=>"◎","Wall"=>"▥",_=>"◈"})+"    "+a.Name,()=>Select(id));
            b.HorizontalAlignment=HorizontalAlignment.Stretch;b.HorizontalContentAlignment=HorizontalAlignment.Left;
            b.Background=Ink(n==index?"20413F":PanelColor);
            b.Foreground=Ink(n==index?Mint:a.Kind switch{"Gem"=>"FFCC72","Goal"=>"C0AEFF",_=>White});
            list.Children.Add(b);
        }
        var obj=view.Scene.Items[index];
        inspector.Children.Add(Label("属性检查器",Gray,12,true));
        inspector.Children.Add(Label(obj.Name,White,19,true));
        inspector.Children.Add(Label("变换    /    Transform",Mint,13,true));
        void Field(string name,float value,Action<float> set,float step=.25f){
            var row=new Grid{ColumnDefinitions=new("*,34,62,34")};
            Put(row,Label(name),0);
            Put(row,Btn("−",()=>set(value-step)),1);
            var v=Label(value.ToString("0.00"),White,14,true);v.HorizontalAlignment=HorizontalAlignment.Center;
            Put(row,v,2);Put(row,Btn("+",()=>set(value+step)),3);
            inspector.Children.Add(row);
        }
        Field("位置 X",obj.X,x=>Change(obj with {X=Math.Clamp(x,-6.4f,6.4f)}));
        Field("位置 Z",obj.Z,z=>Change(obj with {Z=Math.Clamp(z,-4.4f,4.4f)}));
        inspector.Children.Add(Label("组件    /    "+obj.Kind,Mint,13,true));
        if(obj.Kind=="Player")Field("移速",view.Scene.Speed,s=>Commit(view.Scene with {Speed=Math.Clamp(s,1,12)}),.5f);
        var note=Label(obj.Kind switch{
            "Player"=>"动态刚体   ·   Jolt\n锁定 Y 轴及所有旋转\n\nWASD 或方向键移动",
            "Wall"=>"静态刚体   ·   Jolt\n盒碰撞体   1.14 × 1.14",
            "Gem"=>"收集半径   0.70\n靠近自动拾取",
            _=>"传送门   ·   需要 3 枚晶体\n解锁后进入即可通关"
        },Gray);
        note.LineHeight=23;
        inspector.Children.Add(Box(note,"111824",12,6));
        inspector.Children.Add(Label("操作指南",Gray,12,true));
        var help=Label("拖动对象     移动并吸附\nCtrl + S      保存场景\nCtrl + Z      撤销修改\nF5              开始试玩\nEsc            返回编辑",Gray);
        help.LineHeight=26;inspector.Children.Add(help);
        Sync();
    }

    Scene Replace(Item item){
        var items=view.Scene.Items.ToArray();items[view.Selected]=item;
        return view.Scene with {Items=items};
    }
    void Change(Item item)=>Commit(Replace(item));
    void Drag(Vector2 v,bool end){
        beforeDrag??=view.Scene;
        if(!end){
            float Snap(float a,float max)=>Math.Clamp(MathF.Round(a*4)/4,-max,max);
            view.Scene=Replace(view.Scene.Items[view.Selected] with {X=Snap(v.X,6.4f),Z=Snap(v.Y,4.4f)});
            return;
        }
        var next=view.Scene;view.Scene=beforeDrag;beforeDrag=null;
        if(!next.Items.SequenceEqual(view.Scene.Items))Commit(next);
    }
    void Commit(Scene next){
        if(view.Game!=null)return;
        history.Push(view.Scene);future.Clear();view.Scene=next;
        status.Text="场景已修改    ·    Ctrl + S 保存";
        Select(view.Selected);
    }
    void Restore(Stack<Scene> from,Stack<Scene> to){
        if(view.Game!=null || !from.TryPop(out var s))return;
        to.Push(view.Scene);view.Scene=s;Select(view.Selected);status.Text="已恢复场景";
    }
    void Save(){
        try{view.Scene.Save(Program.FilePath);saved=view.Scene;status.Text="已保存 Main.scene";Sync();}
        catch(Exception ex){status.Text=ex.Message;}
    }
    static void Open(string dir)=>Process.Start(new ProcessStartInfo(dir){UseShellExecute=true});
    void Export(){
        try{var path=Program.Export(view.Scene);status.Text="已打包   ·   "+Path.GetFileName(path);Open(path);}
        catch(Exception ex){status.Text=ex.Message;}
    }
    void Start(){
        try{
            view.Scene.Validate();
            view.Game?.Dispose();view.Game=null;
            view.Game=new Run(host,view.Scene);
            paused=false;accum=0;last=clock.Elapsed.TotalSeconds;
            status.Text="运行中    ·    试玩不会改写场景";Sync();
        }catch(Exception e){status.Text=e.Message;}
    }
    void Stop(){
        if(player){Close();return;}
        view.Game?.Dispose();view.Game=null;paused=false;keys.Clear();
        status.Text="已停止    ·    编辑场景已恢复";Sync();
    }
    void Pause(){
        if(view.Game is not {Won:false})return;
        paused=!paused;Sync();
    }
    void Sync(){
        bool edit=view.Game==null;
        list.IsEnabled=inspector.IsEnabled=save.IsEnabled=export.IsEnabled=edit;
        undo.IsEnabled=edit && history.Count>0;redo.IsEnabled=edit && future.Count>0;
        pause.IsEnabled=stop.IsEnabled=!edit;
        play.Content=edit?"▶  试玩":"↻  重开";pause.Content=paused?"继续":"暂停";
        if(!player)Title="Maxy Engine    /    Cube Run    /    Main.scene"+(saved==view.Scene?"":"  *");
        hint.Text=edit?"拖动对象调整位置    ·    F5 试玩":"WASD / 方向键   移动       空格   暂停       R   重开       Esc   "+(player?"退出":"停止");
    }
    void Frame(){
        double now=clock.Elapsed.TotalSeconds;
        double dt=Math.Min(.1,now-last);last=now;
        if(!paused)view.Time+=dt;
        var game=view.Game;
        if(game!=null && !paused && !game.Won){
            int Down(Key a,Key b)=>keys.Contains(a)||keys.Contains(b)?1:0;
            Vector2 dir=new(Down(Key.D,Key.Right)-Down(Key.A,Key.Left),Down(Key.S,Key.Down)-Down(Key.W,Key.Up));
            accum+=dt;
            while(accum>=Run.StepSeconds){game.Advance(dir);accum-=Run.StepSeconds;}
        }
        hud.Text=game==null?"CUBE RUN     /     收集 3 枚晶体，抵达传送门":
            $"◆  {game.Collected.Count} / 3      ·      {game.Seconds:0.0} s      ·      "+(game.Collected.Count==3?"出口已开启":"收集金色晶体");
        win.IsVisible=paused||game?.Won==true;
        if(win.IsVisible)banner.Text=game?.Won==true?$"通关！   {game.Seconds:0.00} 秒     /     R 再来一局":"已暂停    /    空格继续";
        view.InvalidateVisual();
    }
    async void Verify(){
        await Task.Delay(650);
        void Snapshot(string name){
            var size=new PixelSize((int)Bounds.Width,(int)Bounds.Height);
            using var bmp=new RenderTargetBitmap(size);
            bmp.Render(this);bmp.Save(Path.Combine(Program.Root,name+".png"),new PngBitmapEncoderOptions());
        }
        if(!player){
            Snapshot("editor");
            Change(view.Scene.Items[0] with {X=-4});Restore(history,future);
            if(view.Scene!=saved)throw new Exception("Undo failed");
            Start();
        }
        paused=false;keys.Add(Key.W);
        await Task.Delay(700);
        keys.Clear();Snapshot("game");
        if(view.Game==null || view.Game.Position.Y>=saved.Items.Single(i=>i.Kind=="Player").Z-.1f)throw new Exception("Movement failed");
        if(!player){
            Pause();Stop();if(view.Scene!=saved)throw new Exception("Stop failed");
            if(Program.Args.Contains("--export"))Program.Export(view.Scene);
        }
        Close();
    }
}
