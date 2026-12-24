using System;
using System.Drawing;
using System.IO.MemoryMappedFiles;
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
        var tuner=new Tuner();
        var a=new Track(123,48,10000,150000,true,"Title");
        var b=a with {Id=456}; // identical text, different recording
        var f=new Frame(5000,Role.Guest,7,123,10000,150000,120,48);
        Assert(tuner.Decide(f,b,5000).Command==Command.Open);
        tuner.Sent(Command.Open,5000);
        Assert(tuner.Decide(f,b,5100).Command==Command.Quiet);
        var page=b with {Page=123,PageAlbum=48};
        Assert(tuner.Decide(f,page,5120).Command==Command.Select);
        tuner.Sent(Command.Select,5120);
        Assert(tuner.Decide(f,page,5300).Command==Command.Quiet);
        Assert(tuner.Decide(f with {Stamp=22000},page,22000).Command==Command.Missing);
        tuner.ResetTarget(); Assert(tuner.Decide(f,a with {Album=99},5000).Command==Command.Open);
        Assert(tuner.Decide(f with{Album=0},a,5000).Command==Command.Quiet);
        tuner.ResetTarget();
        Assert(tuner.Decide(f,a,5000).Command==Command.Quiet);
        Assert(tuner.Decide(f,a,5100).Command==Command.Quiet);
        Assert(tuner.Decide(f,a,5200).Command==Command.Quiet); // frozen position cannot confirm playback
        Assert(tuner.Decide(f,a with {Position=10210},5210).Command==Command.Listen);
        Assert(tuner.Decide(f,a with {Position=10210},5500)==new Decision(Command.Seek,10500));
        tuner.Sent(Command.Seek,5500);
        Assert(tuner.Decide(f,a,5560).Command==Command.Quiet);
        Assert(tuner.Decide(f,a,6500).Command==Command.Pause);
        tuner.ResetTarget();
        Assert(tuner.Decide(f with{Flags=3},a,5100).Command==Command.Pause);
        Assert(tuner.Decide(f with{Flags=5},a,5100).Command==Command.Pause);
        Assert(tuner.Decide(f with{Song=0},a,5100).Command==Command.Pause);
        Assert(tuner.Decide(f with{Role=Role.Waiting},a,5100).Command==Command.Pause);
        Assert(tuner.Decide(f with{Position=149999},a,5100).Command==Command.Pause);
        Assert(tuner.Decide(f,a with{Duration=160000},5220).Command==Command.Missing);
        Assert(tuner.Decide(f,a with{Reliable=false},5220).Command==Command.Quiet);
        Assert(tuner.Decide(f,a with{Playing=false},5220).Command==Command.Start);
        var h=f with {Role=Role.Host,Flags=4,Song=0,Album=0};
        tuner=new Tuner();
        Assert(tuner.Decide(h,a,5000).Command==Command.Quiet);
        Assert(tuner.Decide(h,a with{Position=10100},5100).Command==Command.Listen);
        Assert(tuner.Decide(h,a with{Playing=false},5140).Command==Command.Quiet && tuner.Paused);
        tuner.Decide(default,a,5200);tuner.ResetTarget();Assert(tuner.Paused);
        tuner.Toggle();Assert(tuner.Decide(h,a with{Playing=false},5200).Command==Command.Start);
        Assert(tuner.Decide(h with{Flags=0},a,5300).Command==Command.Pause);
        Assert(tuner.Decide(h with{Flags=8},a with{Playing=false},5350).Command==Command.Start);
        tuner.Decide(h with{Flags=8},a,5400);
        Assert(tuner.Decide(h with{Flags=8},a with{Position=10100},5500).Command==Command.Relay);
        Assert(tuner.Decide(h with{Flags=8,Role=Role.Solo},a,5520).Command==Command.Pause);
        tuner.Sent(Command.Start,5520);tuner.Next();
        Assert(tuner.Decide(h,a,5530).Command!=Command.Next && tuner.NextPending);
        Assert(tuner.Decide(h with{Stamp=6300},a,6300).Command==Command.Next);
        tuner.Sent(Command.Next,6300);Assert(!tuner.NextPending);
        tuner=new Tuner();
        tuner.Decide(h with{Role=Role.Waiting},a,5000);
        Assert(tuner.Decide(h,a with{Playing=false},5100).Command==Command.Start);
        tuner=new Tuner();
        for(int i=0;i<5;++i) {
            var predicted=a with{Observed=10000,Position=10000+100*i};
            Assert(tuner.Decide(f,predicted,5000+i*100).Command!=Command.Listen);
        }
        Assert(tuner.Decide(f,a with{Reliable=false,Playing=false,Duration=0},5500).Command==Command.Start);
        var gate=new Mixer();gate.Grant(76,1,f,a,35,5100);
        Assert(gate.CanHear(76,1,f,5200,35,true,false,false));
        Assert(!gate.CanHear(77,1,f,5200,35,true,false,false));
        Assert(!gate.CanHear(76,2,f,5200,35,true,false,false));
        Assert(!gate.CanHear(76,1,f,5200,45,true,false,false));
        Assert(!gate.CanHear(76,1,f,5200,35,false,false,false));
        Assert(!gate.CanHear(76,1,f,5200,35,true,true,false));
        Assert(!gate.CanHear(76,1,f,5200,35,true,false,true));
        Assert(!gate.CanHear(76,1,f,5500,35,true,false,false));
        foreach(var wrong in new[]{f with{Flags=3},f with{Song=456},f with{Album=9},f with{Role=Role.Host},f with{Flags=4},default(Frame)})
            Assert(!gate.CanHear(76,1,wrong,5200,35,true,false,false));
        gate.Revoke();Assert(!gate.CanHear(76,1,f,5200,35,true,false,false));
        gate.Grant(76,1,f,a with{Level=false},35,5100);Assert(!gate.CanHear(76,1,f,5200,35,true,false,false));
        for(int i=0;i<300;++i) {
            var id=(ulong)i+5000; var sync=f with {Song=id,Stamp=10000+i*5000,Position=1000+i};
            var local=a with {Id=id, Position=sync.Position};tuner=new Tuner();
            for(int j=0;j<3;++j) {
                int elapsed=j*(75+i%81);
                var cmd=tuner.Decide(sync,local with{Position=local.Position+elapsed},sync.Stamp+elapsed).Command;
                Assert(cmd==(j==2?Command.Listen:Command.Quiet));
            }
            Assert(tuner.Decide(sync,local,sync.Stamp+601).Command==Command.Pause);
        }
        using(var memory=MemoryMappedFile.CreateNew(null,128)) using(var v=memory.CreateViewAccessor()) {
            int serial=0;Bridge.Publish(v,ref serial,1111,Role.Host,a);
            Assert(v.ReadUInt32(68)==0x32525444 && v.ReadUInt64(80)==123 && v.ReadUInt64(112)==48 && v.ReadUInt32(100)==1);
            Assert(v.ReadUInt32(96)==3 && v.ReadInt32(88)==10000 && v.ReadInt32(92)==150000 && v.ReadInt64(72)==1111);
            Bridge.Publish(v,ref serial,1111,Role.Guest,a);Assert(v.ReadUInt64(80)==0 && v.ReadUInt64(112)==0 && v.ReadUInt32(96)==1);
            v.Write(0,2);v.Write(4,Bridge.Magic);v.Write(8,5000L);v.Write(16,123UL);v.Write(24,10000);v.Write(28,150000);
            v.Write(32,7);v.Write(36,2);v.Write(40,120);v.Write(48,48UL);Assert(Bridge.Snapshot(v)==f);
            v.Write(0,3);Assert(Bridge.Snapshot(v)==default);v.Write(0,4);v.Write(4,0x31525444);Assert(Bridge.Snapshot(v)==default);
        }
        Assert(Yandex.Page(123,48)=="https://music.yandex.ru/album/48/track/123");
        Assert(Yandex.Page(123,0)=="https://music.yandex.ru/track/123");
        Assert(!Yandex.Allowed("https://music.yandex.ru.example.org/track/123") && !Yandex.Allowed("https://x@music.yandex.ru"));
        Assert(!Yandex.Music("https://passport.yandex.ru/") && !Yandex.Allowed("javascript:alert(1)") && !Yandex.Allowed("file:///a"));
        Assert(!Track.Ids(0,1) && !Track.Ids(1,ulong.MaxValue) && !Track.Ids(1000000000000,2));
        var radio=new Radio{Volume=-1};Assert(radio.Volume==0);radio.Volume=120;Assert(radio.Volume==100);
        radio.Mute(); radio.Arm();Assert(radio.Muted && radio.Volume==100 && !radio.Enabled);
        if(args.Length==1) {
            ApplicationConfiguration.Initialize();
            if(args[0]=="--web-fixture") {WebFixture.Run();return;}
            using var form=new ConsoleWindow();
            static void Realize(Control c) { _=c.Handle; foreach(Control child in c.Controls) Realize(child); }
            Realize(form);form.PerformAutoScale();form.PerformLayout();
            using var bmp=new Bitmap(form.Width,form.Height);form.DrawToBitmap(bmp,new Rectangle(Point.Empty,form.Size));
            bmp.Save(args[0],System.Drawing.Imaging.ImageFormat.Png);
            var check=form.Controls.OfType<CheckBox>().Single();
            var arm=form.Controls.OfType<Button>().Single(x=>x.Text=="Подключить радио");
            Assert(!arm.Enabled && !check.Checked);check.Checked=true;Assert(!arm.Enabled && !check.Checked);
            var volume=form.Controls.OfType<TrackBar>().Single();volume.Value=81;
            Assert(form.Controls.OfType<Label>().Any(l=>l.Text=="81 %"));
        }
        Console.WriteLine("PASS: "+total+" player checks, no media");
    }
}
