namespace Racha;

public sealed class Timeline : FrameworkElement
{
    readonly Brush track=MainWindow.BrushOf("#292C33"), accent=MainWindow.BrushOf("#C1F87A"), active=MainWindow.BrushOf("#304033");
    readonly Pen grip=new(MainWindow.BrushOf("#243528"),1.8);
    readonly Pen ticks=new(MainWindow.BrushOf("#60847481"),1);
    int drag;
    const double Handle=13;
    public double Total{get;private set;}=1;
    public double Left{get;private set;}
    public double Right{get;private set;}=1;
    public double Head{get;private set;}
    public event Action<double>? Seek;
    public void Init(double duration)
    {
        Total=Math.Max(.01,duration); Left=Head=0; Right=Total; InvalidateVisual();
    }
    public void SetHead(double pos) {Head=Math.Clamp(pos,0,Total); InvalidateVisual();}
    public void SetLeft(double pos) {Left=Math.Clamp(pos,0,Math.Max(0,Right-0.1)); InvalidateVisual();}
    public void SetRight(double pos) {Right=Math.Clamp(pos,Math.Min(Left+0.1,Total),Total); InvalidateVisual();}
    double Span=>Math.Max(ActualWidth-2*Handle,1);
    double X(double time)=>Handle+Span*time/Total;
    double T(double x)=>Math.Clamp((x-Handle)/Span*Total,0,Total);
    protected override void OnRender(DrawingContext dc)
    {
        double w=ActualWidth, h=ActualHeight;
        if(w<30 || h<15)return;
        double l=X(Left),r=X(Right),p=X(Head);
        dc.DrawRectangle(Brushes.Transparent,null,new Rect(0,0,w,h));
        dc.DrawRoundedRectangle(track,null,new Rect(0,5,w,h-10),6,6);
        dc.DrawRoundedRectangle(accent,null,new Rect(l-Handle,4,r-l+2*Handle,h-8),6,6);
        dc.DrawRectangle(active,null,new Rect(l,6,r-l,h-12));
        int count=(int)(Span/9);
        for(int i=1;i<count;i++)
        {
            double x=Math.Round(Handle+Span*i/count)+.5;
            if ((x>=l-Handle && x<=l)||(x>=r && x<=r+Handle))continue;
            double n=i%5==0?8:4;
            dc.DrawLine(ticks,new Point(x,h/2-n),new Point(x,h/2+n));
        }
        foreach(double x in new[]{l-Handle*.5,r+Handle*.5})
            dc.DrawLine(grip,new Point(x,h/2-7),new Point(x,h/2+7));
        dc.DrawRoundedRectangle(Brushes.White,null,new Rect(p-1,0,2,h),1,1);
        dc.DrawRoundedRectangle(Brushes.White,null,new Rect(p-4,0,8,7),2,2);
    }
    int Near(double x)
    {
        if(x>=X(Left)-Handle-2 && x<=X(Left)+1) return -1;
        if(x>=X(Right)-1 && x<=X(Right)+Handle+2) return 1;
        return 2;
    }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        double x=e.GetPosition(this).X;
        drag=Near(x); CaptureMouse(); MoveTo(x); e.Handled=true;
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        double x=e.GetPosition(this).X;
        if(IsMouseCaptured && drag!=0) MoveTo(x);
        Cursor=(drag!=0?drag:Near(x))==2?Cursors.Hand:Cursors.SizeWE;
    }
    void MoveTo(double x)
    {
        if(drag<0){ SetLeft(T(x+Handle/2)); SetHead(Left); }
        else if(drag==1){ SetRight(T(x-Handle/2)); SetHead(Right); }
        else SetHead(T(x));
        Seek?.Invoke(Head);
    }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e){drag=0; ReleaseMouseCapture();}
    protected override void OnLostMouseCapture(MouseEventArgs e){drag=0;}
}
