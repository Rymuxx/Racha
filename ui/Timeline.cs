namespace Racha;

public sealed class Timeline : FrameworkElement
{
    static readonly Brush Track = MainWindow.BrushOf("#282931"), Accent = MainWindow.BrushOf("#8B5CF6"),
        Dim = MainWindow.BrushOf("#B5090A10"), Shadow = MainWindow.BrushOf("#70090A10"),
        Divider = MainWindow.BrushOf("#450F1014"), Tick = MainWindow.BrushOf("#6C737785");
    const double Handle = 14;
    int drag;
    double grabOffset;
    CancellationTokenSource? pending;
    ImageBrush[]? frames;
    DrawingGroup? strip;
    Size stripSize;
    public double Total { get; private set; } = 1;
    public double Left { get; private set; }
    public double Right { get; private set; } = 1;
    public double Head { get; private set; }
    public event Action<double>? Seek;

    public void Init(double duration)
    {
        ClearFrames();
        Total = Math.Max(.01, duration);
        Left = Head = 0;
        Right = Total;
        InvalidateVisual();
    }

    public async Task LoadFramesAsync(string path, CancellationToken token)
    {
        ClearFrames();
        if (token.IsCancellationRequested) return;
        using var request = CancellationTokenSource.CreateLinkedTokenSource(token);
        pending = request;
        int count = ActualWidth > 0 ? Math.Clamp((int)Math.Round(ActualWidth / 94), 10, 14) : 12;
        try
        {
            var data = await MediaTools.TimelineAsync(path, count, request.Token);
            var cells = await Task.Run(() => Decode(data, count), request.Token);
            if (request.IsCancellationRequested || pending != request) return;
            frames = cells;
            strip = null;
            InvalidateVisual();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            // Si el archivo carece de miniaturas utilizables se conserva la regla y el recorte.
            Debug.WriteLine("Miniaturas de vídeo: " + ex.Message);
        }
        finally { if (pending == request) pending = null; }
    }

    public void ClearFrames()
    {
        pending?.Cancel();
        pending = null;
        frames = null;
        strip = null;
        InvalidateVisual();
    }

    static ImageBrush[] Decode(byte[] data, int count)
    {
        using var input = new MemoryStream(data, false);
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = input;
        image.EndInit();
        image.Freeze();
        int width = image.PixelWidth / count;
        if (width <= 0 || width * count != image.PixelWidth) throw new InvalidDataException();
        var result = new ImageBrush[count];
        for (int i = 0; i < count; i++)
        {
            var part = new CroppedBitmap(image, new Int32Rect(i * width, 0, width, image.PixelHeight));
            var cell = new ImageBrush(part) { Stretch = Stretch.UniformToFill };
            cell.Freeze();
            result[i] = cell;
        }
        return result;
    }

    public void SetHead(double pos)
    {
        double value = Math.Clamp(pos, 0, Total);
        if (value == Head) return;
        Head = value;
        InvalidateVisual();
    }
    public void SetLeft(double pos) { Left = Math.Clamp(pos, 0, Math.Max(0, Right - .1)); InvalidateVisual(); }
    public void SetRight(double pos) { Right = Math.Clamp(pos, Math.Min(Left + .1, Total), Total); InvalidateVisual(); }
    double Span => Math.Max(ActualWidth - 2 * Handle, 1);
    double X(double time) => Handle + Span * time / Total;
    double T(double x) => Math.Clamp((x - Handle) / Span * Total, 0, Total);

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        strip = null;
        base.OnRenderSizeChanged(info);
    }

    // Esta capa solo cambia al recibir la tira o al variar el tamaño del editor.
    // Los avances del reproductor reutilizan directamente el dibujo congelado.
    DrawingGroup MakeStrip(double w, double h)
    {
        var group = new DrawingGroup();
        using (var dc = group.Open())
        {
            var band = new Rect(0, 6, w, h - 12);
            dc.PushClip(new RectangleGeometry(band, 6, 6));
            dc.DrawRectangle(Track, null, band);
            if (frames is { Length: > 0 })
            {
                double x = 0;
                for (int i = 0; i < frames.Length; i++)
                {
                    double next = i == frames.Length - 1 ? w : Math.Round(Handle + Span * (i + 1) / frames.Length);
                    dc.DrawRectangle(frames[i], null, new Rect(x, 6, next - x, h - 12));
                    if (i > 0) dc.DrawRectangle(Divider, null, new Rect(x, 6, 1, h - 12));
                    x = next;
                }
            }
            else
            {
                for (int i = 1; i < Span / 10; i++)
                {
                    double size = i % 5 == 0 ? 14 : 6;
                    dc.DrawRectangle(Tick, null, new Rect(Handle + i * 10, (h - size) / 2, 1, size));
                }
            }
            dc.Pop();
        }
        group.Freeze();
        return group;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 44 || h < 32) return;
        double l = X(Left), r = X(Right), p = X(Head);
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
        var size=new Size(w,h);
        if(strip==null || stripSize!=size){strip=MakeStrip(w,h);stripSize=size;}
        dc.DrawDrawing(strip);

        if (Left > 0) dc.DrawRoundedRectangle(Dim, null, new Rect(0, 6, l, h - 12), 6, 6);
        if (Right < Total) dc.DrawRoundedRectangle(Dim, null, new Rect(r, 6, w - r, h - 12), 6, 6);
        dc.DrawRectangle(Accent, null, new Rect(l - 7, 5, r - l + 14, 2.5));
        dc.DrawRectangle(Accent, null, new Rect(l - 7, h - 7.5, r - l + 14, 2.5));
        DrawGrip(dc, l - Handle, h, false);
        DrawGrip(dc, r, h, true);

        dc.DrawRoundedRectangle(Shadow, null, new Rect(p - 2, 2, 4, h - 3), 2, 2);
        dc.DrawRoundedRectangle(Shadow, null, new Rect(p - 5, 0, 10, 9), 3, 3);
        dc.DrawRoundedRectangle(Brushes.White, null, new Rect(p - 1, 0, 2, h), 1, 1);
        dc.DrawRoundedRectangle(Brushes.White, null, new Rect(p - 4.5, 0, 9, 8), 2.5, 2.5);
    }

    static void DrawGrip(DrawingContext dc, double x, double height, bool end)
    {
        dc.DrawRoundedRectangle(Accent, null, new Rect(x, 5, Handle, height - 10), 6, 6);
        dc.DrawRectangle(Accent, null, new Rect(end ? x : x + Handle / 2, 5, Handle / 2, height - 10));
        dc.DrawRoundedRectangle(Brushes.White, null, new Rect(x + Handle / 2 - 1.25, height / 2 - 8, 2.5, 16), 1.25, 1.25);
    }

    int Near(double x)
    {
        if (x >= X(Left) - Handle - 2 && x <= X(Left) + 1) return -1;
        if (x >= X(Right) - 1 && x <= X(Right) + Handle + 2) return 1;
        return 2;
    }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        double x = e.GetPosition(this).X;
        drag = Near(x);
        // Mantener el punto exacto por el que se ha cogido el asa para no saltar al hacer clic.
        grabOffset = drag switch { -1 => x - X(Left), 1 => x - X(Right), _ => 0 };
        CaptureMouse();
        MoveTo(x);
        e.Handled = true;
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        double x = e.GetPosition(this).X;
        if (IsMouseCaptured && drag != 0) MoveTo(x);
        Cursor = (drag != 0 ? drag : Near(x)) == 2 ? Cursors.Hand : Cursors.SizeWE;
    }
    void MoveTo(double x)
    {
        double time = T(x - grabOffset);
        if (drag < 0) { SetLeft(time); SetHead(Left); }
        else if (drag == 1) { SetRight(time); SetHead(Right); }
        else SetHead(time);
        Seek?.Invoke(Head);
    }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { drag = 0; ReleaseMouseCapture(); }
    protected override void OnLostMouseCapture(MouseEventArgs e) { drag = 0; }
}
