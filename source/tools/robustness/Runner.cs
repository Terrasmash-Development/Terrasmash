// SPDX-License-Identifier: GPL-3.0-or-later
using System.Reflection;
using System.Security.Cryptography;
using Terraria;
using MeleeTerraria.Common.Combat;
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.UI.Css;
using MeleeTerraria.Common.Moves;
public static class Runner {
 static int pass,fail;
 static void Check(string name, bool ok) {Console.WriteLine($"CHECK {name} {(ok?"PASS":"FAIL")}");if(ok)pass++;else fail++;}
 static MeleeAction Action(bool hits=false,bool throws=false)=>new("ThrowForward","ThrowF",3,-1,-1,hits?new Hitbox[1]:null,throws?new[]{new ThrowData(0,1,45,1,1)}:null);
 public static void Run(string[] args) {
  for(int i=0;i<Main.npc.Length;i++) Main.npc[i]=new NPC{whoAmI=i,active=false,life=100,width=16,height=16};
  var p=new Player{direction=1};
  if(args[0]=="valid") {Valid(args[1],p);return;}
  if(args[0]=="old") {
   void Throws(string n,Action a){try{a();Check(n,false);}catch(IndexOutOfRangeException){Check(n,true);}}
   Throws("DEF1 old throws",()=>TileCollision.ChooseWindow(Array.Empty<(int,int)>(),0,0,40,30,out _,out _));
   Throws("DEF2 old throws",()=>CssCostume.IsDuplicate(-1,0,0,new[]{0,0},new[]{0},new[]{false}));
   Throws("DEF3 old throws",()=>CpuDummyRules.LocalPort(Array.Empty<bool>(),Array.Empty<int>()));
   Throws("DEF4 old throws",()=>{var g=new GrabState();g.Grab(201);g.UpdateHold(p,5);});
  } else {
   Check("DEF1 empty rejected zero origin",!TileCollision.ChooseWindow(Array.Empty<(int,int)>(),0,0,40,30,out int x,out int y)&&x==0&&y==0);
   for(int a=0;a<=4;a++)for(int b=0;b<=4;b++)for(int c=0;c<=4;c++)if(a!=b||a!=c){
    var cells=new int[a];var costumes=new int[b];var open=Enumerable.Repeat(true,c).ToArray();
    Check($"DEF2 lengths {a}/{b}/{c}",CssCostume.IsDuplicate(-1,0,0,cells,costumes,open)&&CssCostume.Change(-1,0,8,2,1,cells,costumes,open)==2&&CssCostume.FirstFree(-1,0,8,cells,costumes,open)==0);
   }
   for(int a=0;a<=4;a++)for(int b=0;b<=4;b++)if(a<4||b<4){
    var cpu=new bool[a];var chars=new int[b];
    Check($"DEF3 short {a}/{b}",CpuDummyRules.LocalPort(cpu,chars)==-1&&CpuDummyRules.SlotOfPort(cpu,chars,0).All(v=>v==-1)&&CpuDummyRules.HumanSlotOfPort(cpu,chars,0).All(v=>v==-1));
   }
   Check("DEF3 null LocalPort",CpuDummyRules.LocalPort(null,null)==-1);
   Check("DEF3 null SlotOfPort",CpuDummyRules.SlotOfPort(null,null,0).All(v=>v==-1));
   Check("DEF3 null HumanSlotOfPort",CpuDummyRules.HumanSlotOfPort(null,null,0).All(v=>v==-1));
   for(int n=0;n<4;n++)Check($"DEF3 short inverse {n}",CpuDummyRules.PortOfSlot(new int[n],2).SequenceEqual(new[]{2,-1,-1,-1}));
   Check("DEF3 null inverse",CpuDummyRules.PortOfSlot(null,0).SequenceEqual(new[]{0,-1,-1,-1}));
   foreach(int local in new[]{-1,4,int.MinValue,int.MaxValue})Check($"DEF3 invalid local {local}",CpuDummyRules.SlotOfPort(new bool[4],new int[4],local).All(v=>v==-1)&&CpuDummyRules.HumanSlotOfPort(new bool[4],new int[4],local).All(v=>v==-1)&&CpuDummyRules.PortOfSlot(null,local).All(v=>v==-1));
   Check("DEF3 invalid inverse slots ignored",CpuDummyRules.PortOfSlot(new[]{int.MaxValue,4,int.MinValue,-1},0).SequenceEqual(new[]{0,-1,-1,-1}));
   foreach(int index in new[]{-1,-2,int.MinValue,201,int.MaxValue}){var g=new GrabState();g.Grab(index);Check($"DEF4 Grab rejects {index}",g.Target==-1&&!g.Active&&!g.UpdateHold(p,5));}
   foreach(int index in new[]{201,int.MaxValue}){
    var g=new GrabState{Target=index,HeldFrames=5,Pummels=2};Check($"DEF4 mutable hold {index}",!g.UpdateHold(p,5)&&g.Target==-1&&g.HeldFrames==0);
    g.Target=index;g.Pummel(p,Action(true));Check($"DEF4 pummel {index}",g.Target==-1&&g.Pummels==0);
    g.Target=index;g.BeginThrow(Action(false,true));Check($"DEF4 throw {index}",!g.UpdateThrow(p,null)&&!g.Active);
    g.Target=index;g.BeginThrow(Action());typeof(GrabState).GetMethod("Launch",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(g,new object[]{p,null,new ThrowData(0,1,45,1,1)});Check($"DEF4 launch {index}",!g.Active);
   }
  }
  Console.WriteLine($"RESULT {pass} passed {fail} failed");if(fail!=0)Environment.ExitCode=1;
 }
 static void Valid(string path,Player p){
  using var stream=File.Create(path);using var w=new BinaryWriter(stream);var rng=new Random(411);int cases=0;
  for(int test=0;test<12000;test++){
   int n=1+rng.Next(4);var fighters=new (int,int)[n];for(int i=0;i<n;i++)fighters[i]=(rng.Next(-500,500),rng.Next(-500,500));
   w.Write(TileCollision.ChooseWindow(fighters,rng.Next(-100,101),rng.Next(-100,101),40+rng.Next(100),30+rng.Next(70),out int x,out int y));w.Write(x);w.Write(y);
   var cpu=new bool[4];var chars=new int[4];var cells=new int[4];var costumes=new int[4];var open=new bool[4];for(int i=0;i<4;i++){cpu[i]=rng.Next(2)==0;chars[i]=rng.Next(-1,26);cells[i]=rng.Next(-1,26);costumes[i]=rng.Next(4);open[i]=rng.Next(2)==0;}
   int local=CpuDummyRules.LocalPort(cpu,chars);w.Write(local);var slots=CpuDummyRules.SlotOfPort(cpu,chars,local);foreach(int v in slots)w.Write(v);foreach(int v in CpuDummyRules.HumanSlotOfPort(cpu,chars,local))w.Write(v);foreach(int v in CpuDummyRules.PortOfSlot(slots,local))w.Write(v);
   for(int i=0;i<4;i++){w.Write(CssCostume.IsDuplicate(i,cells[i],costumes[i],cells,costumes,open));w.Write(CssCostume.Change(i,cells[i],chars[i],costumes[i],rng.Next(2)==0?-1:1,cells,costumes,open));w.Write(CssCostume.FirstFree(i,cells[i],chars[i],cells,costumes,open));}
   int target=rng.Next(-1,Main.npc.Length);var g=new GrabState();g.Grab(target);WriteGrab(w,g);if(target>=0){var npc=Main.npc[target];npc.active=true;npc.life=100;for(int frame=0;frame<182;frame++){w.Write(g.UpdateHold(p,5));WriteGrab(w,g);w.Write(npc.position.X);w.Write(npc.position.Y);w.Write(npc.velocity.X);w.Write(npc.velocity.Y);}npc.active=false;g.Grab(target);g.Pummel(p,Action(true));WriteGrab(w,g);g.Grab(target);g.BeginThrow(Action());for(int f=0;f<4;f++){w.Write(g.UpdateThrow(p,null));WriteGrab(w,g);}}
   cases++;
  }
  Console.WriteLine($"VALID {cases} combined cases; bytes={stream.Position}");
 }
 static void WriteGrab(BinaryWriter w,GrabState g){w.Write(g.Target);w.Write(g.HeldFrames);w.Write(g.Pummels);w.Write(g.ThrowFrame);w.Write(g.Holding);w.Write(g.Throwing);w.Write(g.Active);}
}
