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
for(int grade=0;grade<4;grade++)
for(int seed=0;seed<128;seed++)
{
    var master=new Guid(seed+1,141,11,new byte[8]);
    var g=new RoughCutSession(master,grade);
    var again=new RoughCutSession(master,grade);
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
