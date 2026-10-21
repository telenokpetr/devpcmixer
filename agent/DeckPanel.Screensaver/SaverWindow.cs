using System.Drawing.Drawing2D;
using System.Globalization;
using System.Runtime.InteropServices;
using DeckPanel.Core.Models;

namespace DeckPanel.Screensaver;

internal sealed class SaverWindow : Form
{
    [DllImport("user32.dll")] private static extern nint SetParent(nint child, nint parent);
    [DllImport("user32.dll")] private static extern bool IsWindow(nint window);
    [DllImport("user32.dll")] private static extern bool GetClientRect(nint window, out NativeRect rect);
    [DllImport("user32.dll", EntryPoint="GetWindowLongW")] private static extern int GetWindowLong(nint window, int index);
    [DllImport("user32.dll", EntryPoint="SetWindowLongW")] private static extern int SetWindowLong(nint window, int index, int value);
    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
    private readonly Feed _feed;
    private readonly nint _parent;
    private readonly Point _initialMouse = Cursor.Position;
    private readonly DateTime _opened = DateTime.UtcNow;
    private readonly System.Windows.Forms.Timer _animation = new() { Interval = 33 };
    private Bitmap? _background;
    private Image? _artwork;
    private Image? _gears;
    private RectangleF _clock, _info, _meter, _fader;
    private string _backgroundKey = "";
    private int _second = -1;
    private double _needle;
    private bool _hasData;
    private double? _mainVolume;
    private bool _mainMuted;
    private readonly Color _fg = Color.FromArgb(244,243,245), _muted = Color.FromArgb(163,169,182), _red = Color.FromArgb(240,82,92);
    public static bool ValidParent(nint handle) => IsWindow(handle);

    public SaverWindow(Feed feed, Rectangle bounds, nint parent = 0)
    {
        _feed=feed; _needle=feed.Latest?.Master ?? 0; _parent=parent; FormBorderStyle=FormBorderStyle.None; BackColor=Color.Black; DoubleBuffered=true; KeyPreview=true; ShowInTaskbar=false;
        if (parent == 0) { StartPosition=FormStartPosition.Manual; Bounds=bounds; TopMost=true; }
        try { _artwork=Image.FromFile(Path.Combine(AppContext.BaseDirectory,"wwwroot","textures","vintage-meter-face.png")); } catch (Exception e) when(e is IOException or ArgumentException) { }
        try { _gears=Image.FromFile(Path.Combine(AppContext.BaseDirectory,"wwwroot","textures","gears-pattern.png")); } catch (Exception e) when(e is IOException or ArgumentException) { }
        Shown += (_,_) =>
        {
            if (_parent!=0)
            {
                SetWindowLong(Handle,-16,(GetWindowLong(Handle,-16) & ~unchecked((int)0x80000000)) | 0x40000000);
                SetParent(Handle,_parent); ResizePreview();
            }
        };
        KeyDown += (_,_) => { if(_parent==0) Close(); };
        MouseDown += (_,_) => { if(_parent==0) Close(); };
        _animation.Tick += (_,_) => AdvanceFrame(); _animation.Start();
    }
    private void ResizePreview()
    {
        if (_parent!=0 && GetClientRect(_parent,out var r)) Bounds=new Rectangle(0,0,r.Right-r.Left,r.Bottom-r.Top);
    }
    internal (Rectangle Meter, Rectangle Fader) DynamicBounds => (Rectangle.Ceiling(_meter),Rectangle.Ceiling(_fader));
    internal void AdvanceFrame()
    {
        if (_parent!=0) { if(!IsWindow(_parent)) { Close(); return; } ResizePreview(); }
        else if((DateTime.UtcNow-_opened).TotalSeconds>1 && (Math.Abs(Cursor.Position.X-_initialMouse.X)>6 || Math.Abs(Cursor.Position.Y-_initialMouse.Y)>6)) { Close(); return; }
        var sample=_feed.Latest;
        var key=$"{ClientSize.Width}:{ClientSize.Height}:{sample?.Settings.ShowAudio}:{sample?.Settings.ShowWeather}:{sample?.Settings.ShowSystem}:{DateTime.Now:yyyyMMdd}";
        if(key!=_backgroundKey) { _backgroundKey=key; BuildBackground(); Invalidate(); }
        var target=sample?.Master ?? 0;
        var hasData=sample?.Master is not null; if(hasData!=_hasData){_hasData=hasData;if(!_meter.IsEmpty)Invalidate(Rectangle.Ceiling(_meter));}
        var before=_needle; _needle+=(target-_needle)*(target>_needle?.42:.15);
        if(Math.Abs(before-_needle)>.02 && !_meter.IsEmpty) Invalidate(Rectangle.Ceiling(_meter));
        if(sample?.MainVolume!=_mainVolume || (sample?.MainMuted ?? false)!=_mainMuted)
        {
            _mainVolume=sample?.MainVolume; _mainMuted=sample?.MainMuted ?? false;
            if(!_fader.IsEmpty) Invalidate(Rectangle.Ceiling(_fader));
        }
        if(_second!=DateTime.Now.Second) { _second=DateTime.Now.Second; Invalidate(Rectangle.Ceiling(_clock)); if(!_info.IsEmpty) Invalidate(Rectangle.Ceiling(_info)); }
    }
    protected override void OnResize(EventArgs e) { base.OnResize(e); _backgroundKey=""; }
    private static GraphicsPath Round(RectangleF rect,float radius)
    {
        var path=new GraphicsPath();var d=radius*2;path.AddArc(rect.X,rect.Y,d,d,180,90);path.AddArc(rect.Right-d,rect.Y,d,d,270,90);path.AddArc(rect.Right-d,rect.Bottom-d,d,d,0,90);path.AddArc(rect.X,rect.Bottom-d,d,d,90,90);path.CloseFigure();return path;
    }
    private void BuildBackground()
    {
        if(ClientSize.Width<20 || ClientSize.Height<20) return;
        _background?.Dispose(); _background=new Bitmap(ClientSize.Width,ClientSize.Height);
        using var g=Graphics.FromImage(_background);g.SmoothingMode=SmoothingMode.AntiAlias;g.Clear(Color.FromArgb(14,15,18));
        if(_gears is not null) { using var pattern=new TextureBrush(_gears);g.FillRectangle(pattern,ClientRectangle); }
        var cfg=_feed.Latest?.Settings ?? new ScreensaverConfig(); float pad=Math.Max(6,ClientSize.Width*.012f),gap=pad;
        var hasSide=cfg.ShowAudio || cfg.ShowWeather || cfg.ShowSystem;
        var portrait=hasSide && ClientSize.Width<ClientSize.Height;
        var left=hasSide && !portrait?(ClientSize.Width-pad*2-gap)*.61f:ClientSize.Width-pad*2;
        _clock=new RectangleF(pad,pad,left,portrait?(ClientSize.Height-pad*2)*.60f:ClientSize.Height-pad*2);
        var side=portrait?new RectangleF(pad,_clock.Bottom+gap,left,ClientSize.Height-pad-_clock.Bottom-gap)
            :new RectangleF(_clock.Right+gap,pad,Math.Max(0,ClientSize.Width-_clock.Right-gap-pad),ClientSize.Height-pad*2);
        _info=cfg.ShowWeather || cfg.ShowSystem ? new RectangleF(side.X,side.Y,portrait && cfg.ShowAudio?(side.Width-gap)*.58f:side.Width, !portrait && cfg.ShowAudio?side.Height*.52f:side.Height):RectangleF.Empty;
        var meterTile=RectangleF.Empty;
        if(cfg.ShowAudio) meterTile=_info.IsEmpty?side:portrait
            ?new RectangleF(_info.Right+gap,side.Y,side.Right-_info.Right-gap,side.Height)
            :new RectangleF(side.X,_info.Bottom+gap,side.Width,side.Bottom-_info.Bottom-gap);
        using var surface=new SolidBrush(Color.FromArgb(34,37,42));
        foreach(var tile in new[]{_clock,_info,meterTile}) if(!tile.IsEmpty){using var path=Round(tile,Math.Max(4,pad));g.FillPath(surface,path);}
        _meter=RectangleF.Empty; _fader=RectangleF.Empty;
        if(!meterTile.IsEmpty)
        {
            var inset=Math.Max(4,pad*.5f);
            var faderHeight=Math.Min(meterTile.Height*.26f,meterTile.Width*.25f);
            _fader=new RectangleF(meterTile.X+inset,meterTile.Bottom-faderHeight-inset,meterTile.Width-inset*2,faderHeight);
            var size=Math.Min(meterTile.Width-inset*2,_fader.Top-meterTile.Top-inset*2);
            _meter=new RectangleF(meterTile.X+(meterTile.Width-size)/2,meterTile.Y+inset,size,size);
            DrawMeterFace(g);
        }
        var radius=Math.Min(_clock.Width,_clock.Height)*.445f;var center=new PointF(_clock.X+_clock.Width/2,_clock.Y+_clock.Height/2);
        using var dial=new SolidBrush(Color.FromArgb(39,42,47));g.FillEllipse(dial,center.X-radius,center.Y-radius,radius*2,radius*2);
        for(var i=0;i<60;i++)
        {
            if(i%15==0)continue;var angle=i*Math.PI/30-Math.PI/2;
            using var pen=new Pen(i%5==0?_muted:_red,Math.Max(1,radius*(i%5==0?.017f:.004f))){StartCap=LineCap.Round,EndCap=LineCap.Round};
            var outer=radius*.98f;var inner=radius*(i%5==0?.91f:.96f);g.DrawLine(pen,center.X+(float)Math.Cos(angle)*inner,center.Y+(float)Math.Sin(angle)*inner,center.X+(float)Math.Cos(angle)*outer,center.Y+(float)Math.Sin(angle)*outer);
        }
        foreach(var (text,dx,dy) in new[]{("12",0f,-.79f),("3",.79f,0f),("6",0f,.79f),("9",-.79f,0f)}) PaintText(g,text,center.X+radius*dx,center.Y+radius*dy,radius*.28f,_fg,true);
    }
    private void DrawMeterFace(Graphics g)
    {
        if(_meter.IsEmpty)return;var old=g.Save();g.TranslateTransform(_meter.X,_meter.Y);g.ScaleTransform(_meter.Width/400,_meter.Height/400);
        if(_artwork is not null) g.DrawImage(_artwork,0,0,400,400);
        else {using var cream=new SolidBrush(Color.FromArgb(238,228,186));g.FillEllipse(cream,38,36,324,324);}
        for(var mark=-18;mark<=18;mark++)
        {
            var angle=(-90+mark/18d*65)*Math.PI/180;var major=mark%6==0;using var pen=new Pen(mark>=6?Color.Brown:Color.FromArgb(55,59,53),major?1.8f:.8f);
            var inner=major?145:152;g.DrawLine(pen,200+(float)Math.Cos(angle)*inner,204+(float)Math.Sin(angle)*inner,200+(float)Math.Cos(angle)*158,204+(float)Math.Sin(angle)*158);
            if(major)PaintText(g,(mark>0?"+":"")+mark,200+(float)Math.Cos(angle)*130,204+(float)Math.Sin(angle)*130,mark==0?18:13,pen.Color,true);
        }
        PaintText(g,"VU",200,140,27,Color.FromArgb(52,59,49),true);PaintText(g,"0 VU = −18 dBFS",200,165,9,Color.FromArgb(98,105,86),true);
        PaintText(g,"D E C K P A N E L",200,265,12,Color.FromArgb(192,181,142),true);PaintText(g,"AUDIO LEVEL / PEAK",200,284,8,Color.FromArgb(155,155,128),true);g.Restore(old);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
        if(_background is null)BuildBackground();if(_background is not null)g.DrawImageUnscaled(_background,0,0);
        if(_clock.IsEmpty)return;
        var now=DateTime.Now;
        if(e.ClipRectangle.IntersectsWith(Rectangle.Ceiling(_clock)))
        {
        DrawInternet(g);
        float r=Math.Min(_clock.Width,_clock.Height)*.445f,cx=_clock.X+_clock.Width/2,cy=_clock.Y+_clock.Height/2;
        Hand(g,cx,cy,r*.78f,(now.Minute+now.Second/60d)*Math.PI/30-Math.PI/2,Math.Max(1,r*.025f),_muted);
        Hand(g,cx,cy,r*.5f,(now.Hour%12+now.Minute/60d)*Math.PI/6-Math.PI/2,Math.Max(2,r*.13f),_fg);
        DotDigits(g,now.Second.ToString("00"),cx+r*.21f,cy-r*.08f,r*.028f);
        var second=now.Second*Math.PI/30-Math.PI/2;using var red=new SolidBrush(_red);var d=r*.13f;g.FillEllipse(red,cx+(float)Math.Cos(second)*r*.98f-d/2,cy+(float)Math.Sin(second)*r*.98f-d/2,d,d);
        }
        if(!_info.IsEmpty && e.ClipRectangle.IntersectsWith(Rectangle.Ceiling(_info))) DrawInfo(g,now);
        if(!_fader.IsEmpty && e.ClipRectangle.IntersectsWith(Rectangle.Ceiling(_fader))) DrawFader(g);
        if(!_meter.IsEmpty && e.ClipRectangle.IntersectsWith(Rectangle.Ceiling(_meter)))
        {
            var old=g.Save();g.TranslateTransform(_meter.X,_meter.Y);g.ScaleTransform(_meter.Width/400,_meter.Height/400);
            var angle=Math.Clamp(_needle*.6-42,-18,18)/18*65*Math.PI/180;
            Hand(g,200,204,149,angle-Math.PI/2,2.5f,Color.FromArgb(19,23,19));using var pivot=new SolidBrush(Color.FromArgb(32,42,31));g.FillEllipse(pivot,191,195,18,18);
            PaintText(g,_feed.Latest?.Master is null?"НЕТ ДАННЫХ":$"{_needle*.6-60:F1} dBFS",200,308,13,Color.FromArgb(230,223,189),true);g.Restore(old);
        }
    }
    private void DrawInfo(Graphics g,DateTime now)
    {
        if(_info.IsEmpty)return;
        var sample=_feed.Latest;var cfg=sample?.Settings ?? new ScreensaverConfig();
        var saved=g.Save();g.SetClip(_info,CombineMode.Intersect);
        // Fit the complete composition, rather than advancing text beyond the tile's bottom.
        var scale=Math.Min(_info.Width/430,_info.Height/340);
        g.TranslateTransform(_info.X+(_info.Width-430*scale)/2,_info.Y+(_info.Height-340*scale)/2);g.ScaleTransform(scale,scale);
        var x=18f;var y=18f;
        PaintText(g,now.ToString("ddd dd MMM",CultureInfo.GetCultureInfo("ru-RU")),x,y,21,_fg);y+=32;
        if(cfg.ShowWeather)
        {
            var weather=sample?.Weather;PaintText(g,weather?.City ?? "DeckPanel",x,y,14,_muted);y+=31;
            var color=weather is not null?Color.FromArgb((int)Math.Clamp(110+weather.Temperature*5,80,255),180,(int)Math.Clamp(230-weather.Temperature*4,100,255)):_muted;
            PaintText(g,weather is null?"—":$"{weather.Temperature:0}°",x,y,74,color);y+=94;
            var condition=weather?.Condition switch { "CLEAR"=>"Ясно", "MOSTLY CLEAR"=>"Малооблачно", "CLOUDY"=>"Облачно", "OVERCAST"=>"Пасмурно", "RAIN"=>"Дождь", "SNOW"=>"Снег", "FOG"=>"Туман", _=>weather?.Condition ?? "Нет связи с агентом" };
            PaintText(g,condition,x,y,16,color);y+=30;
            if(weather is not null)
            {
                foreach(var line in new[]{ $"Ощущается: {weather.FeelsLike:0}°",$"Ветер: {weather.WindSpeed:0.0} м/с",$"Влажность: {weather.Humidity:0}%",$"Осадки: {weather.Precipitation:0.0} мм" })
                {PaintText(g,line,x,y,14,color);y+=21;}
                if(weather.PressureMmHg is not null){PaintText(g,$"Давление: {weather.PressureMmHg:0} мм рт. ст.",x,y,13,color);y+=21;}
                PaintText(g,$"{weather.Source} · обновлено {weather.UpdatedAt.LocalDateTime:HH:mm}",x,y,10,_muted);
            }
        }
        if(cfg.ShowSystem)
        {
            string M(string key,string suffix="") => sample?.Metrics.TryGetValue(key,out var v)==true && v.HasValue?$"{v:0.#}{suffix}":"—";
            var sx=cfg.ShowWeather?308f:18f;
            if(cfg.ShowWeather){using var divider=new Pen(Color.FromArgb(66,68,75));g.DrawLine(divider,294,20,294,320);}
            var sy=18f;
            foreach(var (label,key,unit) in new[]{("CPU","cpu.load","%"),("RAM","ram.used","ГБ"),("HDD","disk.activity","%")})
            {
                PaintText(g,label,sx,sy,14,_muted);PaintText(g,M(key),sx,sy+20,30,_fg);PaintText(g,unit,sx,sy+56,10,_muted);sy+=76;
            }
            PaintText(g,"ТЕМПЕРАТУРА",sx,sy,9,_muted);
            PaintText(g,$"CPU  {M("cpu.temp","°")}",sx,sy+22,16,_fg);
            PaintText(g,$"HDD  {M("disk.temp","°")}",sx,sy+48,16,_fg);
        }
        g.Restore(saved);
    }
    private void DrawFader(Graphics g)
    {
        var saved=g.Save();g.SetClip(_fader,CombineMode.Intersect);
        g.TranslateTransform(_fader.X,_fader.Y);g.ScaleTransform(_fader.Width/430,_fader.Height/104);
        PaintText(g,"MAIN",12,0,23,_red,bold:true);
        PaintText(g,_feed.Latest?.MainVolume is null?"НЕТ ДАННЫХ":_feed.Latest.MainMuted?"БЕЗ ЗВУКА":"ГРОМКОСТЬ",418,8,10,_muted,right:true);
        const float start=26,end=404,railY=74;
        using(var rail=new Pen(Color.FromArgb(235,233,224),7){StartCap=LineCap.Round,EndCap=LineCap.Round})g.DrawLine(rail,start,railY,end,railY);
        using(var tick=new Pen(_fg,1.4f))for(var i=0;i<=20;i++)
        {
            var tx=start+(end-start)*i/20;g.DrawLine(tick,tx,46,tx,i%5==0?60:54);
            if(i%5==0)PaintText(g,(i*5).ToString(),tx,34,13,_fg,true);
        }
        var volume=_feed.Latest?.MainVolume;
        if(volume is not null)
        {
            var cx=start+(end-start)*(float)Math.Clamp(volume.Value/100,0,1);
            var cap=new RectangleF(cx-17,58,34,32);
            using var fill=new LinearGradientBrush(cap,_feed.Latest?.MainMuted==true?Color.FromArgb(125,70,74):Color.FromArgb(255,115,124),Color.FromArgb(132,24,38),LinearGradientMode.Horizontal);
            using var shape=Round(cap,4);g.FillPath(fill,shape);using var edge=new Pen(Color.FromArgb(255,162,165),1);g.DrawPath(edge,shape);
            using var groove=new Pen(Color.FromArgb(255,222,220),2);g.DrawLine(groove,cx,62,cx,86);
        }
        g.Restore(saved);
    }
    private void DrawInternet(Graphics g)
    {
        var status=_feed.Latest?.Internet;var report=status?.Report;
        var x=_clock.X+_clock.Width*.025f;var y=_clock.Y+_clock.Width*.025f;
        var size=Math.Max(4,Math.Min(15,_clock.Width*.022f));
        var box=new RectangleF(x,y,Math.Min(_clock.Width*.42f,size*20),size*3.8f);
        var saved=g.Save();g.SetClip(box,CombineMode.Intersect);
        using var background=new SolidBrush(Color.FromArgb(32,35,40));using var shape=Round(box,Math.Max(2,size*.4f));g.FillPath(background,shape);
        var color=report?.DownloadMbps is not null || report?.GooglePingMs is not null?Color.FromArgb(117,215,180):_muted;
        PaintText(g,status?.Busy==true?"ИНТЕРНЕТ · ПРОВЕРКА":"ИНТЕРНЕТ",x+size*.6f,y+size*.4f,size*.85f,color,bold:true);
        var text=report is null?"Нет измерений":$"↓ {report.DownloadMbps?.ToString("0.#") ?? "—"} Мбит/с · Дом.ру {report.ProviderPingMs?.ToString("0.#") ?? "—"} мс";
        PaintText(g,text,x+size*.6f,y+size*1.9f,size*.8f,_fg);g.Restore(saved);
    }
    private static void Hand(Graphics g,float cx,float cy,float length,double angle,float width,Color color)
    {using var pen=new Pen(color,width){StartCap=LineCap.Round,EndCap=LineCap.Round};g.DrawLine(pen,cx,cy,cx+(float)Math.Cos(angle)*length,cy+(float)Math.Sin(angle)*length);}
    private static void PaintText(Graphics g,string text,float x,float y,float size,Color color,bool centered=false,bool bold=false,bool right=false)
    {using var font=new Font("Segoe UI",Math.Max(4,size),bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel);using var brush=new SolidBrush(color);using var format=new StringFormat{Alignment=centered?StringAlignment.Center:right?StringAlignment.Far:StringAlignment.Near,LineAlignment=centered?StringAlignment.Center:StringAlignment.Near};g.DrawString(text,font,brush,new PointF(x,y),format);}
    private static readonly string[] Digits={"11111/10001/10001/10001/10001/10001/11111","00100/01100/00100/00100/00100/00100/01110","11111/00001/00001/11111/10000/10000/11111","11111/00001/00001/11111/00001/00001/11111","10001/10001/10001/11111/00001/00001/00001","11111/10000/10000/11111/00001/00001/11111","11111/10000/10000/11111/10001/10001/11111","11111/00001/00010/00100/01000/01000/01000","11111/10001/10001/11111/10001/10001/11111","11111/10001/10001/11111/00001/00001/11111"};
    private void DotDigits(Graphics g,string text,float x,float y,float pitch)
    {using var brush=new SolidBrush(_fg);foreach(var ch in text){var rows=Digits[ch-'0'].Split('/');for(var row=0;row<7;row++)for(var col=0;col<5;col++)if(rows[row][col]=='1')g.FillEllipse(brush,x+col*pitch,y+row*pitch,pitch*.88f,pitch*.88f);x+=pitch*6;}}
    protected override void Dispose(bool disposing){if(disposing){_animation.Dispose();_background?.Dispose();_artwork?.Dispose();_gears?.Dispose();}base.Dispose(disposing);}
}
