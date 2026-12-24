using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
namespace DirtRadio;

internal static class Checks
{
    private static int total;
    private static void Assert(bool b,[System.Runtime.CompilerServices.CallerLineNumber] int line=0)
    {if(!b) throw new Exception("Check failed at "+line); ++total;}
    [STAThread]
    private static void Main(string[] args)
    {
        // Never access real media. The optional preview uses a hidden, unconnected form only.
        var tuner=new Tuner();
        var a=new Track("A", "artist", "album",150000,10000,true);
        var b=a with { Title="B" };
        var f=new Frame(5000,Role.Guest,7,Tuner.Key(a),10000,150000,120);
        Assert(Tuner.Key(a)==Tuner.Key(a with{Title=" a  "}));
        Assert(Tuner.Key(b)!=f.Song);
        Assert(Tuner.Key(a with{Album="Live"})!=f.Song);
        Assert(tuner.Decide(f,a,5000,false).Command==Command.Quiet);
        Assert(tuner.Decide(f,a,5050,false).Command==Command.Listen);
        Assert(tuner.Decide(f,a,5500,false)==new Decision(Command.Seek,10500));
        Assert(tuner.Decide(f,a,5520,false).Command==Command.Quiet);
        Assert(tuner.Decide(f,a,5800,false).Command==Command.Pause);
        Assert(tuner.Decide(f with{Flags=3},a,5100,false).Command==Command.Pause);
        Assert(tuner.Decide(f with{Flags=5},a,5100,false).Command==Command.Pause);
        Assert(tuner.Decide(f with{Song=0},a,5100,false).Command==Command.Pause);
        Assert(tuner.Decide(f with{Role=Role.Waiting},a,5100,false).Command==Command.Pause);
        Assert(tuner.Decide(f with{Position=149999},a,5100,false).Command==Command.Pause);
        tuner.Reset();
        Assert(tuner.Decide(f,b,5000,false).Command==Command.Next);
        Assert(tuner.Decide(f,b,5200,false).Command==Command.Quiet);
        Assert(tuner.Decide(f,a with {Playing=false},5210,false).Command==Command.Start);
        Assert(tuner.Decide(f,a,5210,false).Command==Command.Quiet);
        Assert(tuner.Decide(f,a,5220,false).Command==Command.Listen);
        Assert(tuner.Decide(f,a with {DurationMs=160000},5220,false).Command!=Command.Listen);
        tuner.Reset();
        for(int i=0;i<80;i++) {
            long ms=5000+1000*i;
            var cmd=tuner.Decide(f with{Stamp=ms},b,ms,false).Command;
            Assert(cmd==(i<48?Command.Next:Command.Missing));
        }
        var h=f with {Role=Role.Host,Flags=4};
        Assert(tuner.Decide(h,a,5010,false).Command==Command.Listen);
        Assert(tuner.Decide(h,a,5010,true).Command==Command.Pause);
        Assert(tuner.Decide(h with{Flags=0},a,5010,false).Command==Command.Pause);
        Assert(tuner.Decide(h with{Flags=8},a,5010,false).Command==Command.Relay);
        Assert(tuner.Decide(h with{Flags=8,Role=Role.Solo},a,5010,false).Command==Command.Pause);
        Assert(tuner.Decide(h with{Role=Role.Solo},a,5010,false).Command==Command.Listen);
        Assert(tuner.Decide(h,a with{DurationMs=0},5010,false).Command==Command.Pause);
        var radio=new Radio{Volume=-1};Assert(radio.Volume==0);radio.Volume=120;Assert(radio.Volume==100);
        radio.Mute(); Assert(radio.Muted && radio.Volume==100 && !radio.Enabled);
        if(args.Length==1) {
            ApplicationConfiguration.Initialize();
            using var form=new ConsoleWindow();
            static void Realize(Control c) { _=c.Handle; foreach(Control child in c.Controls) Realize(child); }
            Realize(form);
            form.PerformAutoScale(); form.PerformLayout();
            Console.WriteLine($"DPI={form.DeviceDpi}, baseline={form.AutoScaleDimensions}, screen={form.CurrentAutoScaleDimensions}, width={form.ClientSize}");
            using var bmp=new Bitmap(form.Width,form.Height);form.DrawToBitmap(bmp,new Rectangle(Point.Empty,form.Size));
            bmp.Save(args[0],System.Drawing.Imaging.ImageFormat.Png);
            var check=form.Controls.OfType<CheckBox>().Single();
            var arm=form.Controls.OfType<Button>().Single(x=>x.Text=="Подключить радио");
            Assert(!arm.Enabled && !check.Checked);check.Checked=true;Assert(arm.Enabled);
            var volume=form.Controls.OfType<TrackBar>().Single();volume.Value=81;
            Assert(form.Controls.OfType<Label>().Any(l=>l.Text=="81 %"));
        }
        Console.WriteLine("PASS: "+total+" player checks, no media");
    }
}
