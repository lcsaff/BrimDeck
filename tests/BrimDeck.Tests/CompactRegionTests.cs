using BrimDeck.Core;
internal static class CompactRegionTests
{
 public static void Run(Action<string,bool> check)
 {
  var attention=new CompactRegion(48,20);
  var reflow=CompactRegions.Arrange([attention,new CompactRegion(30,30)],70,8,1,1);
  check("A self-fitting fixed region gives up excess width before clipping its neighbors",reflow.Room[0]<48&&reflow.Room[0]>=20&&reflow.Room.Sum()+reflow.Placement.Gap<=70.001);
  var calls=new List<int>();
  var agenda=new CompactRegion(100,10,FitOrder:0);
  var fixedClock=new CompactRegion(30,30);
  double Choose(int index,double room){calls.Add(index);return index==0?10:20;}
  var fitted=CompactRegions.Fit([agenda,attention,fixedClock],110,8,Choose);
  check("Earlier fit priority gives up its optional words before the later group",calls.SequenceEqual([0])&&fitted[0].Preferred==10&&fitted[1].Preferred==48);
  calls.Clear();fitted=CompactRegions.Fit([agenda,attention,fixedClock],80,8,Choose);
  check("The later group fits only after the earlier group reaches its marks",calls.SequenceEqual([0,1])&&fitted[0].Preferred==10&&fitted[1].Preferred==20);
  var fittedPlan=CompactRegions.Arrange(fitted,80,8,1,1);
  check("Discrete fitted widths reclaim spare room into gaps without clipping",fittedPlan.Room.Sum()+2*fittedPlan.Placement.Gap<=80.001);
  var guarded=CompactRegions.Fit([agenda,attention,new CompactRegion(76,20,[20,20,20],8),new CompactRegion(188,18,Text:true),fixedClock],200,8,(index,room)=>index==0?20:20);
  var guardedPlan=CompactRegions.Arrange(guarded,200,8,1,1);
  check("Fitting optional words reserves both the text minimum and a complete carousel item",guardedPlan.Room[2]>=20&&guardedPlan.Room[3]>=18&&guardedPlan.Room.Sum()+4*guardedPlan.Placement.Gap<=200.001);
  calls.Clear();CompactRegions.Fit([agenda,attention,fixedClock],300,8,Choose);
  check("Natural-width rows keep the full wording without invoking the fitter",calls.Count==0);
  var readings=new CompactRegion(162,50,[50,50,50],6,NaturalLeadingGap:true);
  var clock=new CompactRegion(40,40);
  check("Auto width preserves the original secondary-region and fixed-face gaps",CompactRegions.NaturalWidth([readings,clock],8)==218);
  check("A reading alone has no extra external gap",CompactRegions.NaturalWidth([readings],8)==162);
  check("Fixed width reserves a whole reading rather than the whole strip",CompactRegions.RequiredWidth([readings,clock],8)==98);
  var narrow=CompactRegions.Arrange([readings,clock],98,8,1,1);
  check("A narrow reading viewport stops on a complete item",narrow.Room[0]==50&&narrow.Travel[0]==112);
  check("Fixed clock remains whole beside a reading carousel",narrow.Room[1]==40);
  var wide=CompactRegions.Arrange([readings,clock],218,8,1,1);
  check("Auto width shows all readings without carousel travel",wide.Room[0]==162&&wide.Travel[0]==0);
  var rings=new CompactRegion(76,20,[20,20,20],8,PrimaryItems:true);
  var shared=CompactRegions.Arrange([rings,readings,clock],140,8,1,1);
  check("Both independent item groups retain at least one whole item",shared.Room[0]>=20&&shared.Room[1]>=50);
  check("Both item viewports rest only at whole-item windows",CompactSpacing.Window(rings.Items!,8,shared.Room[0]).Count>0&&CompactSpacing.Window(readings.Items!,6,shared.Room[1]).Count>0);
  var title=new CompactRegion(188,46,Text:true);
  var music=CompactRegions.Arrange([title,readings,clock],300,8,1,1);
  check("Flexible text gives room down to its own fixed-prefix minimum",music.Room[0]>=46&&music.Room.Sum()+music.Placement.Gap*2<=300.001);
  var flowing=CompactRegions.Arrange([rings,readings,clock],143,8,1,1,1);
  check("Continuous resize uses available intermediate viewport widths",flowing.Room[0]+flowing.Room[1]>=shared.Room[0]+shared.Room[1]);
  check("A flowing viewport does not run a scrolling cycle",flowing.Travel.All(value=>value==0));
  foreach(double dpi in new[]{1d,1.25,1.5,2,3})
  {
   var plan=CompactRegions.Arrange([rings,readings,clock],200,8,1,dpi);
   check($"Compact regions share whole device-pixel origins at {dpi}",plan.Placement.Left.All(value=>Math.Abs(value*dpi-Math.Round(value*dpi))<1e-7));
  }
 }
}
