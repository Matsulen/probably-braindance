using BraindanceExpansion;
using static BraindanceExpansion.RoughCutSession;

int count=0;
void Check(bool value,string name)
{
    if (!value) throw new Exception(name);
    count++;
}
var screen=new RoughCutScreen();
var columns=Enumerable.Range(0,Samples).ToArray();
int Pixel(int x,int y)
{
    var p=screen.Pixels[(Height-1-y)*Width+x];
    return (p.r<<16) | (p.g<<8) | p.b;
}

var tempo=new RoughCutSession(Guid.Empty,2);
int bx=SpeedX+SpeedWidth/2, by=SpeedY+SpeedHeight/2;
bool AtTime(double time) => tempo.Tracks.All(t=>t.WaveColumn(0)==(int)(time*t.ColumnsPerSecond)%Samples);
Check(tempo.Speed==1 && tempo.At(bx,by)==Hit.Speed && tempo.At(SpeedX-1,by)==Hit.None &&
    tempo.At(SpeedX+SpeedWidth,by)==Hit.None && !tempo.AdvanceWave(.01),"speed button and sub-column scroll");
Check(tempo.AdvanceWave(1.125) && AtTime(1.125) && tempo.Click(bx,by) && tempo.Speed==2 &&
    !tempo.AdvanceWave(1.125) && AtTime(1.125),"switching to double speed keeps every visible offset");
Check(tempo.AdvanceWave(1.625) && AtTime(2.125) && tempo.Click(bx,by) && tempo.Speed==1 &&
    !tempo.AdvanceWave(1.625) && AtTime(2.125),"double speed applies only to subsequent time");
Check(tempo.AdvanceWave(2) && AtTime(2.5) && tempo.Tracks.All(t=>t.Cuts==0 && !t.Ready),
    "normal speed resumes without losing fractional motion or changing the puzzle");

// Put each remaining gap across the seam, leaving a single pixel on one side.
var moving=new RoughCutSession(Guid.Empty,3);
for(int lane=0;lane<3;lane++)
{
    int y=FirstRow+lane*RowStep+25;
    if(lane!=0) Check(moving.Click(30,y) && moving.Current.Cuts==0,"select without cutting");
    var t=moving.Current;
    for(int id=0;id<t.GapCount;id++)
    {
        int first=columns.First(x=>t.Gap(x)==id);
        int offset=first+1;
        double time=(offset+.25)/t.ColumnsPerSecond;
        moving.AdvanceWave(time);
        Check(!moving.AdvanceWave(time),"no redraw at the same time");
        screen.Draw(moving,-1,-1);
        foreach(int x in columns)
        {
            bool expected=t.Gap((x+offset)%Samples)>=0;
            Check((moving.At(WaveX+x,y)==Hit.Cut)==expected && (Pixel(WaveX+x,y)==0xf0b56f)==expected,
                "every displayed gap agrees with hit testing after scrolling and splicing");
        }
        int edge=WaveX+Samples-1;
        screen.Draw(moving,edge,y);
        Check(Pixel(WaveX,y-14)==0xfff09b && Pixel(edge,y-14)==0xfff09b &&
            Pixel(edge+1,y-18)!=0xfff09b && Pixel(edge-1,y-18)!=0xfff09b,
            "both halves highlight without painting past the narrow fragment");
        Check(!moving.Click(WaveX-1,y) && !moving.Click(edge+1,y) &&
            moving.Click(id%2==0?edge:WaveX,y) && t.Cuts==id+1 && columns.All(x=>t.Gap(x)!=id),
            "either half cuts the original gap once, never outside the lane");
    }
    Check(t.Tune(t.Target),"trimmed moving track can still be tuned");
}
Check(moving.Ready && moving.AdvanceWave(100) && moving.Tracks.All(t=>t.WaveColumn(0)==0) &&
    moving.At(355,233)==Hit.Finish,"wave wraps without changing gain or finish");

var loop=new RoughCutSession(Guid.Empty,3);
long allocated=GC.GetAllocatedBytesForCurrentThread();
for(int x=0;x<Samples;x++)
{
    loop.AdvanceWave((x+.25)/loop.Current.ColumnsPerSecond);
    screen.Draw(loop,WaveX,FirstRow+25);
}
Check(GC.GetAllocatedBytesForCurrentThread()==allocated,"scrolling the pixel buffer allocates nothing");

for(int grade=0;grade<4;grade++)
for(int seed=0;seed<128;seed++)
{
    var master=new Guid(seed+1,141,11,new byte[8]);
    var g=new RoughCutSession(master,grade);
    var again=new RoughCutSession(master,grade);
    Check(g.Tracks.Select(t=>t.ColumnsPerSecond).Order().SequenceEqual(new[]{24,30,36}),
        "each session assigns all three speeds once");
    Check(!g.Ready && g.At(350,235)==Hit.None && g.At(406,15)==Hit.Close,"initial state");
    int[] order=seed%2==0 ? [0,2,1] : [1,0,2];
    int done=0;
    foreach(int i in order)
    {
        var t=g.Tracks[i];
        int y=FirstRow+i*RowStep+25;
        if(g.Selected!=i)
        {
            int at=columns.First(x=>t.Gap(x)>=0)+WaveX;
            Check(g.At(at,y)==Hit.Select && g.Click(at,y) && g.Selected==i && t.Cuts==0,"selection does not cut");
        }
        Check(columns.All(x=>t.Amplitude(x)==again.Tracks[i].Amplitude(x)) && t.Target==again.Tracks[i].Target,
            "reopening keeps the same signal");
        Check(!t.Ready && !g.Click(WaveX+1,y) && !g.Click(279,237) && !t.Tune(t.Target),
            "signal cannot be cut or tuned prematurely");
        Check(t.GapCount==new[]{2,2,3,4}[grade] && t.Tolerance==new[]{2,1,1,0}[grade],"difficulty parameters");
        for(int c=0;c<t.GapCount;c++)
        {
            int id=(seed+c+i)%t.GapCount;
            var band=columns.Where(x=>t.Gap(x)==id).ToArray();
            int middle=band[band.Length/2];
            Check(band.Length>=18 && band.Length==band[^1]-band[0]+1 && band.All(x=>t.Amplitude(x)==0),
                "each flat span is continuous and clickable");
            if(seed<4)screen.Draw(g,WaveX+middle,y);
            Check(g.Click(WaveX+middle,y) && t.Cuts==c+1 && !g.Click(WaveX+middle,y) &&
                columns.All(x=>t.Gap(x)!=id),"one click removes only the selected span");
            Check(!g.Ready && !t.Ready && g.At(350,235)==Hit.None,"cutting alone never completes a lane");
        }
        Check(columns.All(x=>t.Amplitude(x)>0) && !t.Cut(-1) && !t.Cut(Samples),"both gaps gone");
        Check(g.Slide(MeterX-100) || t.Level==0,"slider minimum");
        Check(t.Level==0 && !g.Click(84,237) && g.Click(282,237) && t.Level==1,"buttons and lower bound");
        Check(g.Slide(MeterX+MeterWidth+100) && t.Level==Steps && !g.Click(278,237),"slider maximum");
        Check(g.Turn(DialX,DialY-18) && t.Level==Steps/2 && !g.Turn(DialX,DialY),"rotary control");
        for(int value=0;value<=Steps;value++)
        {
            g.Click(MeterX+value*MeterWidth/Steps,237);
            Check(t.Level==value && t.Ready==(Math.Abs(value-t.Target)<=t.Tolerance),"meter position and tolerance");
            if(seed==0)screen.Draw(g,-1,-1);
        }
        g.Click(MeterX+t.Target*MeterWidth/Steps,237);
        done++;
        Check(t.Ready && g.Ready==(done==3) && (g.At(355,233)==Hit.Finish)==g.Ready,"finish gate");
    }
    screen.Draw(g,355,233);
    Check(g.Current.Tune(0) && !g.Ready && g.At(355,233)==Hit.None,"leaving the band hides Finish again");
}
Console.WriteLine($"PASS {count} waveform checks on 128 masters at each of 4 grades, variable cut orders and every control position");
if(args.Length==3 && args[0]=="--proof") Proof.Export(args[1],int.Parse(args[2]));

// Only the four-channel carrier is substituted. The game logic and pixel renderer are linked above.
namespace UnityEngine
{
    public readonly struct Color32(byte r,byte g,byte b,byte a)
    {
        public readonly byte r=r, g=g, b=b, a=a;
    }
}
