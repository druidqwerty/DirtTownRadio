using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DirtRadio;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        using var singleton=new Mutex(true,@"Local\DirtTownRadio.Player.v1",out bool first);
        if(!first) return;
        ApplicationConfiguration.Initialize();
        Application.Run(new ConsoleWindow());
    }
}

internal sealed class ConsoleWindow : Form
{
    private static readonly Color Coal=Color.FromArgb(25,29,32), PanelInk=Color.FromArgb(39,45,49),
        Accent=Color.FromArgb(255,192,63), Dim=Color.FromArgb(188,199,205), Paper=Color.FromArgb(244,246,245);
    private static readonly string Folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DirtTownRadio");
    private static readonly string UserVolume=Path.Combine(Folder,"volume.txt");
    private readonly Radio radio=new();
    private readonly System.Windows.Forms.Timer pulse=new(){ Interval=40 };
    private readonly CheckBox consent;
    private readonly Label track,state,mode,level,quality;
    private readonly Button arm,mute,pause,next,apply;
    private readonly TrackBar slider;
    private readonly Button library;
    private bool closing,qualityBusy,wasOn;
    private int lastKeys;
    private long saveAfter;

    public ConsoleWindow()
    {
        Text="Dirt Town Radio  /  Яндекс Музыка";
        SuspendLayout();
        ClientSize=new Size(530,646); FormBorderStyle=FormBorderStyle.FixedSingle;
        StartPosition=FormStartPosition.CenterScreen; MaximizeBox=false;
        BackColor=Coal; ForeColor=Paper; Font=new Font("Segoe UI",10);
        int initial=35;
        try { if(File.Exists(UserVolume) && int.TryParse(File.ReadAllText(UserVolume),out int v)) initial=Math.Clamp(v,0,100); }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException) { }
        radio.Volume=initial;
        Caption("DIRT TOWN   /   RADIO",24,15,300,32,14,Accent,true);
        Caption("ЯНДЕКС МУЗЫКА",335,19,170,25,9,Dim,true,ContentAlignment.MiddleRight);
        var face=new Panel {BackColor=PanelInk,Bounds=new Rectangle(24,58,482,118)}; Controls.Add(face);
        mode=Caption("ОЖИДАНИЕ ПОДКЛЮЧЕНИЯ",16,10,450,22,9,Accent,true,parent:face);
        track=Caption("Яндекс Музыка",14,35,452,36,15,Paper,true,parent:face);
        state=Caption("Радио отключено",16,72,450,42,9,Dim,parent:face);
        Caption("Громкость",24,188,185,26,11,Paper,true);
        level=Caption(initial+" %",355,188,151,26,11,Accent,true,ContentAlignment.MiddleRight);
        slider=new TrackBar {Minimum=0,Maximum=100,Value=initial,SmallChange=5,LargeChange=10,TickFrequency=5,
            TickStyle=TickStyle.None,AutoSize=false,Bounds=new Rectangle(18,219,495,34),AccessibleName="Громкость радио"};
        slider.ValueChanged+=(_,_)=>{radio.Volume=slider.Value;level.Text=slider.Value+" %";saveAfter=Environment.TickCount64+400;};
        Controls.Add(slider);
        mute=ActionButton("Без звука",24,257,150,()=>radio.Mute());
        pause=ActionButton("Пауза эфира",190,257,150,()=>radio.Toggle());
        next=ActionButton("Следующий",356,257,150,()=>radio.Next());
        Caption("В игре: Ctrl + ↑ / ↓  громкость     Ctrl + M  звук     Ctrl + →  трек",24,301,482,23,9,Dim);
        apply=ActionButton("Превосходное",24,340,150,()=>SetQuality());
        quality=Caption("Настройка качества в окне радио.\nОбычное приложение не затрагивается.",188,324,318,76,9,Dim);
        library=ActionButton("Открыть Яндекс Музыку",24,403,482,async ()=>await radio.ShowPlayer());
        Caption("Войдите в Яндекс Музыку. Хост выбирает трек в этом окне.\nГостям не нужен общий плейлист или скачанные песни.",24,448,482,52,10,Paper);
        const string promise="Я вошёл и разрешаю радио управлять моей библиотекой:\nвключать трек хоста, менять позицию и громкость,\nвыбирать качество «Превосходное».";
        consent=new CheckBox { Bounds=new Rectangle(25,506,20,65), AccessibleName=promise };
        Controls.Add(consent);
        var terms=Caption(promise,47,506,462,65,9.5f,Dim);
        terms.Click+=(_,_)=>{if(consent.Enabled) consent.Checked=!consent.Checked;};
        arm=ActionButton("Подключить радио",24,585,482,()=>{
            if(radio.Enabled) {radio.Disconnect();consent.Checked=false;}
            else if(consent.Checked && radio.Ready) {radio.Arm();SetQuality();}
            RefreshPanel();
        },true);
        consent.CheckedChanged+=(_,_)=>RefreshPanel();
        pulse.Tick+=(_,_)=>{radio.Pulse();Hotkeys();RefreshPanel();if(saveAfter>0 && Environment.TickCount64>=saveAfter)SaveLevel();};
        RefreshPanel();
        Shown+=(_,_)=>pulse.Start();
        FormClosing+=Shutdown;
        AutoScaleDimensions=new SizeF(96,96); AutoScaleMode=AutoScaleMode.Dpi;
        ResumeLayout(true);
    }
    private async void SetQuality()
    {
        if(qualityBusy || radio.Player is not { Active:true } current) return;
        qualityBusy=true; apply.Enabled=false; quality.Text="Проверяю выбор в плеере…";
        var result=await Quality.SelectSuperb(current);
        if(!closing) {quality.Text=radio.Player==current?result:"Нет подключения к плееру";qualityBusy=false;}
    }
    private void SaveLevel()
    {
        try {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(UserVolume+".tmp",radio.Volume.ToString());
            File.Move(UserVolume+".tmp",UserVolume,true);
        } catch(Exception e) when(e is IOException or UnauthorizedAccessException) { level.Text=radio.Volume+" % • не сохранено"; }
        saveAfter=0;
    }
    private void Shutdown(object? sender,FormClosingEventArgs e)
    {
        closing=true; pulse.Stop();radio.Disconnect(); if(saveAfter!=0) SaveLevel();
    }
    private void RefreshPanel()
    {
        bool on=radio.Enabled;
        bool reset=wasOn && !on;wasOn=on;
        if(reset || radio.Player==null) consent.Checked=false;
        apply.Enabled=!qualityBusy && radio.Ready;
        library.Text=radio.Player==null?"Открыть Яндекс Музыку":"Показать плеер Яндекс Музыки";
        consent.Enabled=!on && radio.Ready; arm.Enabled=on || (consent.Checked && radio.Ready);
        arm.Text=on?"Отключить радио":"Подключить радио";
        pause.Enabled=next.Enabled=on && radio.IsHost;
        pause.Text=radio.Paused?"Продолжить":"Пауза эфира";
        mute.Text=radio.Muted?"Вернуть звук":"Без звука";
        mode.Text=radio.Info.Length==0?"ОЖИДАНИЕ ПОДКЛЮЧЕНИЯ":radio.Info.ToUpperInvariant();
        track.Text=radio.Title; state.Text=radio.Status;
    }
    private Label Caption(string text,int x,int y,int w,int h,float size,Color color,bool bold=false,
        ContentAlignment align=ContentAlignment.MiddleLeft,Control? parent=null)
    {
        var label=new Label{Text=text,Bounds=new Rectangle(x,y,w,h),Font=new Font("Segoe UI",size,bold?FontStyle.Bold:FontStyle.Regular),
            TextAlign=align,ForeColor=color,UseMnemonic=false,AutoEllipsis=true};
        (parent??this).Controls.Add(label); return label;
    }
    private Button ActionButton(string text,int x,int y,int width,Action action,bool main=false)
    {
        var b=new Button{Bounds=new Rectangle(x,y,width,38),FlatStyle=FlatStyle.Flat,Text=text,
            Font=new Font("Segoe UI",10,FontStyle.Bold),BackColor=main?Accent:PanelInk,ForeColor=main?Coal:Paper,Cursor=Cursors.Hand};
        b.FlatAppearance.BorderSize=0; b.Click+=(_,_)=>action();
        b.Paint+=(_,e)=>{
            if(b.Enabled) return;
            e.Graphics.Clear(main?Color.FromArgb(80,70,44):PanelInk);
            TextRenderer.DrawText(e.Graphics,b.Text,b.Font,b.ClientRectangle,main?Accent:Dim,
                TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine);
        };
        Controls.Add(b); return b;
    }
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h,out int pid);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    private void Hotkeys()
    {
        int keys=0;
        if(radio.Enabled && GetWindowThreadProcessId(GetForegroundWindow(),out int pid)!=0 && pid!=0 && pid==radio.GamePid && GetAsyncKeyState(17)<0) {
            keys=(GetAsyncKeyState(38)<0?1:0)|(GetAsyncKeyState(40)<0?2:0)|(GetAsyncKeyState('M')<0?4:0)|(GetAsyncKeyState(39)<0?8:0);
        }
        int fresh=keys&~lastKeys;lastKeys=keys;
        if((fresh&1)!=0) slider.Value=Math.Min(100,slider.Value+5);
        if((fresh&2)!=0) slider.Value=Math.Max(0,slider.Value-5);
        if((fresh&4)!=0) radio.Mute(); if((fresh&8)!=0) radio.Next();
    }
}
