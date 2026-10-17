// SPDX-License-Identifier: GPL-3.0-or-later
using MeleeTerraria.Common.Engine;
using System.Text.Json;
using System.Runtime.InteropServices;
if(!MeleeCore.TryLoad(args[0],out var error)) throw new Exception(error);
if(MeleeCore.Handshake(2)!=0)throw new Exception("handshake");MeleeCore.SetVerbose(0);
bool on = args.Length<3 || args[2]!="old";
var outputs=new List<object>();int checks=0,failures=0;
void Rc(int rc,string label){if(rc<0&&rc!=-17)throw new Exception(label+" "+rc+" "+MeleeCore.LastError());}
void Case(string name,int kind,int article,float side=0,int down=0,bool aerial=false,int copied=-1)
{
 Rc(MeleeCore.Reset(),"reset");Rc(MeleeCore.Init(args[1]),"init");
 Rc(MeleeCore.LoadCollision(new float[]{-1000,0,2000,0},2,new[]{0,1,-1,-1,-1,-1,1,0},1),"floor");
 int players=copied<0?4:1;
 for(int slot=0;slot<4;slot++)Rc(MeleeCore.SetSlot(slot,copied<0?kind:slot==0?4:slot==1?copied:-1,copied<0?slot*300:slot==1?12:0,20,slot==1&&copied>=0?-1:1),"slot");Rc(MeleeCore.CreateFighters(),"create");
 var pads=new MtbPad[4]; var items=new MtbItemState[256]; var seen=new HashSet<uint>(); var launches=new Dictionary<uint,(int Frame,float X,float Y)>(); var covered=new bool[4];
 for(int i=0;i<70;i++)Rc(MeleeCore.StepPads(pads,4),"settle");
 if(copied>=0)
 {
  for(int f=0;f<160;f++) {pads[0]=new MtbPad{Buttons=f<90?0x200u:0,StickY=f>=90&&f<115?-1:0};Rc(MeleeCore.StepPads(pads,4),"inhale/swallow");}
  Array.Clear(pads);Rc(MeleeCore.ReadStateSlot(0,out var kirby),"Kirby state");Console.WriteLine($"COPY {name} action={kirby.ActionState}");
  if(!MeleeCore.TryGetLoadedExport("mtb_replace_slot",out var fn))throw new Exception("replace export");
  Rc(Marshal.GetDelegateForFunctionPointer<ReplaceFn>(fn)(1,-1,0,0,1),"remove swallowed rival");
 }
 if(on)for(int slot=0;slot<players;slot++)Rc(NativeAutoAim.Set(slot,true,slot*300+120,120),"aim");

 for(int f=0;f<420;f++)
 {
  int beat=f%140;
  bool b=beat<50 || beat==80 || beat==110;
  pads[0]=new MtbPad{Buttons=b?0x200u:0,StickX=b?side:0,StickY=b?down:0};
  // Peach throws the held turnip with a neutral A after down-B finishes.
  if(kind==12 && beat==70)pads[0]=new MtbPad{Buttons=0x100};
  if(aerial && beat<12)pads[0]=new MtbPad{Buttons=0x400};
  for(int slot=1;slot<players;slot++)pads[slot]=pads[0];
  Rc(MeleeCore.StepPads(pads,4),"step");int n=MeleeCore.ReadItems(items,items.Length);Rc(n,"items");
  for(int i=0;i<n;i++)
  {
   var a=items[i];float speed=MathF.Sqrt(a.VelX*a.VelX+a.VelY*a.VelY);
   if(a.Kind!=article||a.Held!=0||speed<0.00001f)continue;
   if(launches.TryGetValue(a.Uid,out var launch) && f-launch.Frame<=5 && a.Kind is 54 or 55 or 89 or 91 or 95 or 100 or 136 or 137 or 147 or 149 or 154)
   {
    float error=MathF.Abs(a.VelX*launch.Y-a.VelY*launch.X)/(speed*MathF.Sqrt(launch.X*launch.X+launch.Y*launch.Y));
    bool flight=error<0.002f && a.VelX*launch.X+a.VelY*launch.Y>0;checks++;if(!flight)failures++;
    if(!flight)Console.WriteLine($"FLIGHT {name} P{a.OwnerSlot+1} age={f-launch.Frame} sinError={error} FAIL");
   }
   if(!seen.Add(a.Uid))continue;
   launches[a.Uid]=(f,a.VelX,a.VelY);
   if(a.OwnerSlot<0 || a.OwnerSlot>=4)throw new Exception("owner");covered[a.OwnerSlot]=true;float originX=a.PosX-a.VelX,originY=a.PosY-a.VelY;
   float dx=a.OwnerSlot*300+120-originX,dy=120-originY;
   float cross=MathF.Abs(a.VelX*dy-a.VelY*dx)/(speed*MathF.Sqrt(dx*dx+dy*dy));
   bool ok=cross<0.002f && a.VelX*dx+a.VelY*dy>0;
   checks++;if(!ok)failures++;
   Console.WriteLine($"SHOT {name} P{a.OwnerSlot+1} frame={f} kind={a.Kind} pos={a.PosX},{a.PosY} v={a.VelX},{a.VelY} sinError={cross} {(ok?"PASS":"FAIL")}");
   outputs.Add(new{name,f,a.Kind,a.VelX,a.VelY,cross,ok});
  }
 }
 for(int slot=0;slot<players;slot++){checks++;if(!covered[slot])failures++;Console.WriteLine($"COVER {name} P{slot+1} {(covered[slot]?"PASS":"FAIL no moving article")}");}
}
Case("Mario fire",8,48);Case("Dr Mario pill",22,49);Case("Fox laser",2,54);Case("Falco laser",20,55);
Case("Link arrow",6,64);Case("Young Link arrow",21,65);Case("Link boomerang",6,60,1);Case("Young Link boomerang",21,61,1);
Case("Ness PK fire",11,66,1);Case("Ness PK flash",11,68);Case("Sheik needles",19,79);
Case("Pikachu ground jolt",13,89);Case("Pichu ground jolt",24,91);
Case("Samus charge",16,94);Case("Samus smash missile",16,95,1);Case("Samus soft missile",16,95,0.75f);Case("Peach turnip",12,99,0,-1);Case("Mewtwo shadowball",10,112);
Case("Pikachu aerial launch",13,89,0,0,true);Case("Pichu aerial launch",24,91,0,0,true);
Case("Luigi fire",7,105,0,0);
Case("Ice Climber ice",14,106,0,0);
Case("Yoshi thrown egg",17,86,0,1);
Case("Game Watch chef",3,122,0,0);
Case("Bowser flame",5,100,0,0);
Case("Kirby cutter beam",4,50,0,1);
Case("Kirby Mario fire",4,130,0,0,false,8);
Case("Kirby Dr Mario pill",4,131,0,0,false,22);
Case("Kirby Luigi fire",4,132,0,0,false,7);
Case("Kirby Ice Climber ice",4,133,0,0,false,14);
Case("Kirby Fox laser",4,136,0,0,false,2);
Case("Kirby Falco laser",4,137,0,0,false,20);
Case("Kirby Link arrow",4,140,0,0,false,6);
Case("Kirby Young Link arrow",4,141,0,0,false,21);
Case("Kirby Mewtwo shadowball",4,144,0,0,false,10);
Case("Kirby Ness PK flash",4,145,0,0,false,11);
Case("Kirby Pikachu jolt",4,147,0,0,false,13);
Case("Kirby Pichu jolt",4,149,0,0,false,24);
Case("Kirby Samus charge",4,151,0,0,false,16);
Case("Kirby Sheik needles",4,152,0,0,false,19);
Case("Kirby Bowser flame",4,154,0,0,false,5);
Case("Kirby Game Watch chef",4,155,0,0,false,3);
Console.WriteLine($"RESULT {checks} checks {failures} failures; native spawn/movement pipeline on={on}");
File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"shots.json"),JsonSerializer.Serialize(outputs));
Environment.ExitCode=failures==0?0:1;




[UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int ReplaceFn(int slot,int kind,float x,float y,float facing);
