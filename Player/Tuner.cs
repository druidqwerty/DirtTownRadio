using System;
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace DirtRadio;

internal enum Command { Quiet, Pause, Start, Next, Previous, Seek, Listen, Relay, Missing }
internal readonly record struct Decision(Command Command, long Target=0);

// The only cross-machine identifier is a short fingerprint of local media metadata.
// Neither paths, song names nor player commands are accepted from a remote peer.
internal sealed class Tuner
{
    private long nextStep;
    private int skips;
    private ulong target,previous,observed,confirmed;
    private bool wentBack;
    public static bool Valid(Track t) => !string.IsNullOrWhiteSpace(t.Title) && t.DurationMs is >=1000 and <=86400000 &&
        t.PositionMs>=0 && t.PositionMs<t.DurationMs;
    public static ulong Key(Track t)
    {
        static string Part(string s) => s.Trim().Normalize(NormalizationForm.FormC).ToUpperInvariant();
        var digest=SHA256.HashData(Encoding.UTF8.GetBytes(Part(t.Title)+"\0"+Part(t.Artist)+"\0"+Part(t.Album)));
        return BinaryPrimitives.ReadUInt64LittleEndian(digest);
    }
    public void Reset() { skips=0; target=previous=observed=confirmed=0; nextStep=0; wentBack=false; }
    public Decision Decide(Frame f, Track t, long now, bool paused)
    {
        Decision stop=new(t.Playing ? Command.Pause : Command.Quiet);
        if(!f.Fresh(now) || !Valid(t)) return stop;
        if(f.Role is Role.Solo or Role.Host) {
            if(paused || !(f.Seated || (f.Role==Role.Host && f.Listeners))) return stop;
            if(!t.Playing) return new(Command.Start);
            return new(f.Seated ? Command.Listen : Command.Relay);
        }
        if(!f.HasProgram(now)) {confirmed=0; return stop;}
        if(f.Song!=target) { target=f.Song; skips=0; wentBack=false; nextStep=0; confirmed=0; }
        var key=Key(t);
        if(key!=observed) { previous=observed; observed=key; }
        if(key!=target || Math.Abs(t.DurationMs-f.Length)>850) {
            confirmed=0;
            // Only move through an explicitly connected offline queue. No online lookup.
            if(skips>=48) return new(Command.Missing);
            if(now<nextStep) return new(Command.Quiet);
            nextStep=now+850; ++skips;
            if(previous==target && !wentBack) {wentBack=true; return new(Command.Previous);}
            return new(Command.Next);
        }
        skips=0;
        var desired=f.Target(now);
        if(desired>=t.DurationMs-300) return stop;
        if(Math.Abs(desired-t.PositionMs)>220) {
            confirmed=0;
            if(now<nextStep) return new(Command.Quiet);
            nextStep=now+600;
            return new(Command.Seek,desired);
        }
        nextStep=0;
        if(!t.Playing) { confirmed=0; return new(Command.Start); }
        if(confirmed!=key) {confirmed=key; return new(Command.Quiet);}
        return new(Command.Listen);
    }
}
