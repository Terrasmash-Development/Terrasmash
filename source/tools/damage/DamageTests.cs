// SPDX-License-Identifier: GPL-3.0-or-later
using MeleeTerraria.Common.Combat;
using Terraria;
using Terraria.ID;
using C=MeleeTerraria.Common.Combat.NpcDamageNormalization.Category;
class Test {
static int checks,fails; static bool old=Environment.GetCommandLineArgs().Contains("old");
static void Check(bool ok,string msg){checks++;if(!ok){fails++;Console.WriteLine("FAIL "+msg);}}
static int D(int hp,float d,float hits)=> old ? Math.Max(1,(int)Math.Round(d)) : NpcDamageNormalization.Damage(hp,d,10,hits,1);
static int Main(){
CombatPolicyTests.Run(Check);
foreach(var (hits,hp) in new[]{(2.5f,1000),(20f,1000),(100f,11000)}) {
 Check(D(hp,10,hits)==(int)Math.Round(hp/hits),$"typical hit count {hits}");
 Check(D(hp*2,10,hits)==D(hp,10,hits)*2,$"double HP same fraction {hits}");
 Check(D(hp,20,hits)==D(hp,10,hits)*2,$"move ratio {hits}"); }
Check(NpcDamageNormalization.Damage(1000,0,10,20,1)==0,"zero damage");
Check(NpcDamageNormalization.Damage(1000,10,11,20,0)==0,"disable damage");
Check(NpcDamageNormalization.Damage(1,0.1f,10,100,1)==1,"positive minimum");
Check(NpcDamageNormalization.Damage(1000,float.NaN,10,20,1)==0,"NaN rejected");
Check(NpcDamageNormalization.Classify(false,false,false,45,18,40)==C.Normal,"Zombie normal");
Check(NpcDamageNormalization.Classify(false,false,true,6000,100,80)==C.Large,"Mothron miniboss");
Check(NpcDamageNormalization.Classify(true,false,false,2800,100,110)==C.Boss,"Eye boss");
Check(NpcDamageNormalization.Classify(false,true,false,20000,100,100)==C.Boss,"pillar boss set");
Check(NpcDamageNormalization.Classify(false,false,false,500,20,20)==C.Large,"life threshold");
Check(NpcDamageNormalization.Classify(false,false,false,250,48,48)==C.Large,"size threshold");
Check(NpcDamageNormalization.Classify(false,false,false,249,48,48)==C.Normal,"size alone insufficient");
Terraria.Main.npc[0]=new NPC{whoAmI=0,active=true,boss=true,lifeMax=80000};
Terraria.Main.npc[1]=new NPC{whoAmI=1,active=true,realLife=0,lifeMax=300};
Check(NpcDamageProfile.LifeMax(Terraria.Main.npc[1])==80000,"Destroyer shared scaled life");
Check(NpcDamageProfile.VictimKey(Terraria.Main.npc[1])==NpcDamageProfile.VictimKey(Terraria.Main.npc[0]),"worm AOE dedupe");
Check(NpcDamageProfile.Category(Terraria.Main.npc[1])==C.Boss,"worm category inherited");
Terraria.Main.npc[2]=new NPC{whoAmI=2,type=NPCID.EaterofWorldsHead,active=true,lifeMax=65};
Terraria.Main.npc[3]=new NPC{whoAmI=3,type=NPCID.EaterofWorldsBody,active=true,lifeMax=150};
Terraria.Main.npc[2].ai[0]=3; Terraria.Main.npc[3].ai[1]=2;
NpcDamageProfile.Snapshot(); Check(NpcDamageProfile.LifeMax(Terraria.Main.npc[3])==215,"Eater independent pool");
Terraria.Main.npc[2].active=false; NpcDamageProfile.Snapshot();Check(NpcDamageProfile.LifeMax(Terraria.Main.npc[3])==215,"Eater max retained after split");
Check(NpcDamageProfile.VictimKey(Terraria.Main.npc[2])==NpcDamageProfile.VictimKey(Terraria.Main.npc[3]),"Eater AOE dedupe");
Terraria.Main.npc[3].active=false;NpcDamageProfile.Snapshot(); Terraria.Main.npc[3].active=true;NpcDamageProfile.Snapshot();Check(NpcDamageProfile.LifeMax(Terraria.Main.npc[3])==150,"Eater next encounter reset");
NpcDamageProfile.Strike(Terraria.Main.npc[1],10,1); Check(Terraria.Main.npc[1].LastDamage==800,"fallback final normalized damage ignores modifiers");
Check(Terraria.Main.npc[1].LastHide,"fallback hit hides the Terraria floating number");
foreach(float hits in new[]{2.5f,20f,100f}) for(int d=1;d<100;d++) Check(D(110000,d+1,hits)>D(110000,d,hits),"strict ordering "+hits+" "+d);
BossScale(); BossPartScale(); BossPartScaleR3(); BossNorm(); BossRushLife(); BossBurnDamage(); Pillars();
Console.WriteLine($"DAMAGE TESTS {checks-fails}/{checks}, failures {fails}, old={old}");return fails==0?0:1;
}
// N12: bosses/minibosses use FighterToBossDamageScale, every other enemy FighterToNpcDamageScale, once, in both routes.
static void BossScale(){
var cfg=HitBridgeConfig.Instance; Terraria.Main.npc[3].active=false;
NPC N(int slot,int type,int life,int w,int h,bool boss=false,int realLife=-1){var n=new NPC{whoAmI=slot,type=type,active=true,lifeMax=life,width=w,height=h,boss=boss,realLife=realLife};Terraria.Main.npc[slot]=n;return n;}
var slime=N(20,100,25,24,18); var tortoise=N(21,101,600,58,42); var modded=N(22,999,30000,200,200);
var king=N(23,102,2000,108,88,true); var eye=N(24,103,2800,100,110,true); var mothron=N(25,NPCID.Mothron,5000,100,80);
NPCID.Sets.ShouldBeCountedAsBoss[200]=true; var pillar=N(26,200,20000,130,270);
NPCID.Sets.DangerThatPreventsOtherDangers[201]=true; var probe=N(27,201,200,30,30);
N(28,104,80000,38,38,true); var seg=N(29,105,300,38,38,false,28);
var head=N(30,NPCID.EaterofWorldsHead,65,38,38); var body=N(31,NPCID.EaterofWorldsBody,150,38,38); var tail=N(32,NPCID.EaterofWorldsTail,220,38,38);
head.ai[0]=31; body.ai[1]=30; body.ai[0]=32; tail.ai[1]=31;
NPC[] normals={slime,tortoise,modded}, bosses={king,eye,mothron,pillar,probe,seg,head,body,tail};
int H(NPC n)=>NpcDamageProfile.NormalizedDamage(n,10,cfg);
int S(NPC n){n.LastDamage=-1;NpcDamageProfile.Strike(n,10,1);return n.LastDamage;}
cfg.FighterToNpcDamageScale=3; cfg.FighterToBossDamageScale=1; cfg.FighterToBossPartDamageScale=2; NpcDamageProfile.Snapshot();
foreach(var (n,want,name) in new[]{(slime,30,"slime x3"),(tortoise,90,"large normal x3"),(modded,4500,"unflagged big modded stays normal"),
 (king,20,"King Slime x1"),(eye,28,"Eye x1"),(mothron,250,"Mothron x1"),(pillar,200,"pillar set x1"),(probe,10,"danger set x1"),
 (seg,800,"boss worm segment x1"),(head,4,"Eater head x1"),(body,4,"Eater body x1"),(tail,4,"Eater tail x1")}) {
 Check(H(n)==want,$"N12 {name}: {H(n)} != {want}"); Check(S(n)==want,$"N12 Strike route {name}: {S(n)} != {want}"); }
foreach(var n in normals) Check(NpcDamageProfile.DamageScale(n,cfg)==3,"N12 normal scale "+n.type);
foreach(var n in bosses) Check(NpcDamageProfile.DamageScale(n,cfg)==1,"N12 boss scale "+n.type);
cfg.FighterToNpcDamageScale=5; cfg.FighterToBossDamageScale=2;   // applied once: x2 or x5, never x10/x6/x4
Check(H(slime)==50&&S(slime)==50,"N12 normal 5 once"); Check(H(king)==40&&S(king)==40,"N12 boss 2 once"); Check(H(mothron)==500,"N12 miniboss 2 once");
cfg.FighterToNpcDamageScale=0; cfg.FighterToBossDamageScale=1;
foreach(var n in normals) Check(H(n)==0&&S(n)==-1,"N12 normal 0 disables normal "+n.type);
Check(H(king)==20&&S(king)==20&&H(seg)==800&&H(body)==4,"N12 normal 0 keeps boss 1");
cfg.FighterToNpcDamageScale=3; cfg.FighterToBossDamageScale=0;
foreach(var n in bosses) Check(H(n)==0&&S(n)==-1,"N12 boss 0 disables boss "+n.type);
Check(H(slime)==30&&S(slime)==30&&H(tortoise)==90,"N12 boss 0 keeps normal 3");
cfg.FighterToBossDamageScale=float.NaN; Check(H(king)==0&&H(slime)==30,"N12 NaN boss scale");
cfg.FighterToNpcDamageScale=1; cfg.FighterToBossDamageScale=1; cfg.FighterToBossPartDamageScale=1;
}
// N12 R2: boss parts use FighterToBossPartDamageScale; precedence boss/miniboss > part > normal; the Martian Probe is normal
// for this scale only (IsBossOrMiniboss and Category unchanged); the guard needs all three scales off.
static void BossPartScale(){
var cfg=HitBridgeConfig.Instance;
NPC N(int slot,int type,int life,int w,int h,bool boss=false,int realLife=-1){var n=new NPC{whoAmI=slot,type=type,active=true,lifeMax=life,width=w,height=h,boss=boss,realLife=realLife};Terraria.Main.npc[slot]=n;return n;}
var slime=N(40,100,25,24,18); var tortoise=N(41,101,600,58,42); var minion=N(42,106,100,30,30); var king=N(43,102,2000,108,88,true);
var hand=N(44,NPCID.SkeletronHand,600,52,52); var pcan=N(45,NPCID.PrimeCannon,7000,52,52); var saw=N(46,NPCID.PrimeSaw,9000,52,52);
var vice=N(47,NPCID.PrimeVice,9000,52,52); var laser=N(48,NPCID.PrimeLaser,6000,52,52); var ghead=N(49,NPCID.GolemHead,25000,70,70);
var fistL=N(50,NPCID.GolemFistLeft,10000,40,30); var fistR=N(51,NPCID.GolemFistRight,10000,40,30); var tent=N(52,NPCID.PlanterasTentacle,1000,24,24);
var turret=N(53,NPCID.MartianSaucerTurret,5000,40,16); var scan=N(54,NPCID.MartianSaucerCannon,3500,46,36); var shipcan=N(55,NPCID.PirateShipCannon,2000,30,30);
NPCID.Sets.DangerThatPreventsOtherDangers[NPCID.MartianProbe]=true; var mprobe=N(56,NPCID.MartianProbe,500,42,72);
var flaggedPart=N(57,NPCID.SkeletronHand,600,52,52,true); N(58,107,80000,38,38,true); var linkedPart=N(59,NPCID.GolemFistLeft,10000,40,30,false,58);
NPC[] parts={hand,pcan,saw,vice,laser,ghead,fistL,fistR,tent,turret,scan,shipcan}, normals={slime,tortoise,minion,mprobe};
int H(NPC n)=>NpcDamageProfile.NormalizedDamage(n,10,cfg);
int S(NPC n){n.LastDamage=-1;NpcDamageProfile.Strike(n,10,1);return n.LastDamage;}
cfg.FighterToNpcDamageScale=3; cfg.FighterToBossDamageScale=1; cfg.FighterToBossPartDamageScale=2; NpcDamageProfile.Snapshot();
foreach(var (n,want,name) in new[]{(slime,30,"slime x3"),(tortoise,90,"large normal x3"),(minion,120,"unlisted minion x3"),(king,20,"King Slime x1"),
 (hand,60,"Skeletron hand x2"),(pcan,700,"Prime cannon x2"),(saw,900,"Prime saw x2"),(vice,900,"Prime vice x2"),(laser,600,"Prime laser x2"),
 (ghead,2500,"Golem head x2"),(fistL,1000,"Golem left fist x2"),(fistR,1000,"Golem right fist x2"),(tent,100,"Plantera tentacle x2"),
 (turret,500,"Saucer turret x2"),(scan,350,"Saucer cannon x2"),(shipcan,200,"Pirate Ship cannon x2"),(mprobe,75,"Martian Probe x3"),
 (flaggedPart,6,"part flagged boss x1"),(linkedPart,800,"part linked to a boss root x1")}) {
 Check(H(n)==want,$"N12R2 {name}: {H(n)} != {want}"); Check(S(n)==want,$"N12R2 Strike route {name}: {S(n)} != {want}"); }
foreach(var n in parts) { Check(NpcDamageProfile.BossPart(n.type),"N12R2 listed part "+n.type); Check(NpcDamageProfile.DamageScale(n,cfg)==2,"N12R2 part scale "+n.type); }
foreach(var n in normals) { Check(!NpcDamageProfile.BossPart(n.type),"N12R2 not a part "+n.type); Check(NpcDamageProfile.DamageScale(n,cfg)==3,"N12R2 normal scale "+n.type); }
Check(NpcDamageProfile.DamageScale(king,cfg)==1&&NpcDamageProfile.DamageScale(flaggedPart,cfg)==1&&NpcDamageProfile.DamageScale(linkedPart,cfg)==1,"N12R2 boss beats part");
Check(NpcDamageProfile.IsBossOrMiniboss(mprobe),"N12R2 Probe still boss/miniboss for camera, effects and incoming reactions");
Check(NpcDamageProfile.Category(mprobe)==C.Large,"N12R2 Probe category unchanged (Large)");
foreach(var n in parts) Check(!NpcDamageProfile.IsBossOrMiniboss(n),"N12R2 part is not boss/miniboss "+n.type);
cfg.FighterToBossPartDamageScale=4;   // applied once
Check(H(hand)==120&&S(hand)==120&&H(saw)==1800,"N12R2 part 4 once"); Check(H(slime)==30&&H(king)==20&&H(mprobe)==75,"N12R2 part 4 leaves others");
cfg.FighterToBossPartDamageScale=0;
foreach(var n in parts) Check(H(n)==0&&S(n)==-1,"N12R2 part 0 disables part "+n.type);
Check(H(slime)==30&&S(slime)==30&&H(king)==20&&S(king)==20&&H(mprobe)==75&&H(linkedPart)==800,"N12R2 part 0 keeps normal 3 and boss 1");
cfg.FighterToBossPartDamageScale=float.NaN; Check(H(hand)==0&&H(slime)==30&&H(king)==20,"N12R2 NaN part scale");
cfg.FighterToNpcDamageScale=0; cfg.FighterToBossDamageScale=0; cfg.FighterToBossPartDamageScale=2;
foreach(var n in parts) Check(H(n)>0&&S(n)==H(n),"N12R2 normal 0 and boss 0 keep part 2 "+n.type);
Check(H(slime)==0&&H(king)==0&&H(mprobe)==0&&S(mprobe)==-1,"N12R2 normal 0 and boss 0 disable those groups");
foreach(var (nv,bv,pv,want) in new[]{(0f,0f,0f,false),(float.NaN,float.NaN,float.NaN,false),(0f,float.NaN,-1f,false),(0f,0f,2f,true),(0f,1f,0f,true),(3f,0f,0f,true),(3f,1f,2f,true)}) {
 cfg.FighterToNpcDamageScale=nv; cfg.FighterToBossDamageScale=bv; cfg.FighterToBossPartDamageScale=pv;
 Check(NpcDamageProfile.AnyDamageScale(cfg)==want,$"N12R2 guard {nv}/{bv}/{pv} -> {want}"); }
cfg.FighterToNpcDamageScale=1; cfg.FighterToBossDamageScale=1; cfg.FighterToBossPartDamageScale=1;
}
// N12 R3/R4: The Hungry and The Hungry II are parts (x2); Moon Lord's head and hands are parts although vanilla flags
// them boss (checked before the boss rule, scale only), Moon Lord's core stays a boss (x1).
static void BossPartScaleR3(){
var cfg=HitBridgeConfig.Instance;
NPC N(int slot,int type,int life,int w,int h,bool boss=false){var n=new NPC{whoAmI=slot,type=type,active=true,lifeMax=life,width=w,height=h,boss=boss};Terraria.Main.npc[slot]=n;return n;}
var hungry=N(70,NPCID.TheHungry,240,30,30); var hungry2=N(71,NPCID.TheHungryII,80,30,32);
var mlHead=N(72,NPCID.MoonLordHead,45000,38,56,true); var mlHand=N(73,NPCID.MoonLordHand,25000,46,66,true); var mlCore=N(74,NPCID.MoonLordCore,50000,46,66,true);
var hand=N(75,NPCID.SkeletronHand,600,52,52,true);   // any other part flagged boss: the boss rule still wins (R2 precedence)
int H(NPC n)=>NpcDamageProfile.NormalizedDamage(n,10,cfg);
int S(NPC n){n.LastDamage=-1;NpcDamageProfile.Strike(n,10,1);return n.LastDamage;}
cfg.FighterToNpcDamageScale=3; cfg.FighterToBossDamageScale=1; cfg.FighterToBossPartDamageScale=2; NpcDamageProfile.Snapshot();
foreach(var (n,want,name) in new[]{(hungry,192,"The Hungry x2"),(hungry2,64,"The Hungry II x2 (R4)"),(mlHead,900,"Moon Lord head x2"),(mlHand,500,"Moon Lord hand x2"),
 (mlCore,500,"Moon Lord core x1"),(hand,6,"other part flagged boss x1")}) {
 Check(H(n)==want,$"N12R3 {name}: {H(n)} != {want}"); Check(S(n)==want,$"N12R3 Strike route {name}: {S(n)} != {want}"); }
Check(NpcDamageProfile.BossPart(NPCID.TheHungry)&&NpcDamageProfile.BossPart(NPCID.TheHungryII),"N12R4 Hungry and Hungry II both listed");
Check(NpcDamageProfile.PartOverBoss(NPCID.MoonLordHead)&&NpcDamageProfile.PartOverBoss(NPCID.MoonLordHand)&&!NpcDamageProfile.PartOverBoss(NPCID.MoonLordCore)
 &&!NpcDamageProfile.PartOverBoss(NPCID.SkeletronHand),"N12R3 only Moon Lord head and hands override the boss rule");
Check(NpcDamageProfile.DamageScale(mlHead,cfg)==2&&NpcDamageProfile.DamageScale(mlHand,cfg)==2&&NpcDamageProfile.DamageScale(mlCore,cfg)==1&&NpcDamageProfile.DamageScale(hungry,cfg)==2
 &&NpcDamageProfile.DamageScale(hungry2,cfg)==2,"N12R4 scales: head 2, hand 2, core 1, Hungry 2, Hungry II 2");
Check(NpcDamageProfile.IsBossOrMiniboss(mlHead)&&NpcDamageProfile.IsBossOrMiniboss(mlHand)&&NpcDamageProfile.IsBossOrMiniboss(mlCore),"N12R3 Moon Lord pieces still boss for camera, effects and incoming reactions");
Check(NpcDamageProfile.Category(mlHead)==C.Boss&&NpcDamageProfile.Category(mlHand)==C.Boss&&NpcDamageProfile.Category(hungry)==C.Normal,"N12R3 categories unchanged (Moon Lord pieces Boss, Hungry Normal)");
cfg.FighterToBossPartDamageScale=0;
Check(H(mlHead)==0&&S(mlHead)==-1&&H(mlHand)==0&&H(hungry)==0&&H(mlCore)==500&&S(mlCore)==500&&H(hungry2)==0,"N12R4 part 0: Moon Lord head/hands, Hungry and Hungry II off, core unchanged");
cfg.FighterToBossPartDamageScale=2; cfg.FighterToBossDamageScale=0;
Check(H(mlCore)==0&&S(mlCore)==-1&&H(mlHead)==900&&S(mlHead)==900&&H(mlHand)==500&&H(hungry)==192,"N12R3 boss 0: core off, Moon Lord head/hands and Hungry keep x2");
cfg.FighterToNpcDamageScale=1; cfg.FighterToBossDamageScale=1; cfg.FighterToBossPartDamageScale=1;
}
// boss-damage-norm (round 3, the hybrid calibration of research G11 + G12): the per-boss factor on the boss and part scales. The
// time-to-kill curve of every vanilla boss with the real conversion (synthetic NPCs with the decompiled Classic lives, 10 % hits, the
// default scales with bosses at 3) against the target curve H, the Off parity with the N12 selection, the known mod encounters
// (Calamity) and the generic mod bosses, and what stays untouched (minibosses, event bosses, normal enemies, categories).
static void BossNorm(){
var cfg=HitBridgeConfig.Instance; for(int i=0;i<Terraria.Main.maxNPCs;i++) Terraria.Main.npc[i].active=false;   // the earlier blocks' NPCs are done
NPC N(int slot,int type,int life,int w,int h,bool boss=false,int realLife=-1,bool fly=true){var n=new NPC{whoAmI=slot,type=type,active=true,lifeMax=life,width=w,height=h,boss=boss,realLife=realLife,noGravity=fly};Terraria.Main.npc[slot]=n;return n;}
int Kill(NPC n){int d=NpcDamageProfile.NormalizedDamage(n,10,cfg);return d<1?100000:(NpcDamageProfile.LifeMax(n)+d-1)/d;}
// the N12 selection before this task, by hand: the Off parity's reference
float OldScale(NPC n)=>NpcDamageProfile.PartOverBoss(n.type)?cfg.FighterToBossPartDamageScale:(n.type!=NPCID.MartianProbe&&NpcDamageProfile.IsBossOrMiniboss(n))?cfg.FighterToBossDamageScale
 :NpcDamageProfile.BossPart(n.type)?cfg.FighterToBossPartDamageScale:cfg.FighterToNpcDamageScale;
int Old(NPC n,float d)=>NpcDamageNormalization.Damage(NpcDamageProfile.LifeMax(n),d,10,cfg.HitsFor(NpcDamageProfile.Category(n)),OldScale(n));
cfg.FighterToNpcDamageScale=3; cfg.FighterToBossDamageScale=3; cfg.FighterToBossPartDamageScale=2;
var B=BossDamageNormalization.Vanilla; BossDamageNormalization.Encounter V(string n)=>B.First(x=>x.Name==n);
// the pools that must die in each fight (slot, type, Classic life, size, boss flag)
var pools=new Dictionary<string,NPC[]>{
 ["King Slime"]=new[]{N(100,50,2000,98,92,true)}, ["Eye of Cthulhu"]=new[]{N(101,4,2800,100,110,true)},
 ["Brain of Cthulhu"]=Enumerable.Range(0,20).Select(i=>N(102+i,267,100,30,30)).Append(N(122,266,1250,160,110,true)).ToArray(),
 ["Queen Bee"]=new[]{N(123,222,3400,66,66,true)}, ["Skeletron"]=new[]{N(124,35,4400,80,102,true)}, ["Deerclops"]=new[]{N(125,668,7000,60,154,true)},
 ["Wall of Flesh"]=new[]{N(126,113,8000,100,100,true)}, ["Queen Slime"]=new[]{N(127,657,18000,114,100,true)},
 ["The Twins"]=new[]{N(128,125,20000,100,110,true),N(129,126,23000,100,110,true)}, ["The Destroyer"]=new[]{N(130,134,80000,38,38,true)},
 ["Skeletron Prime"]=new[]{N(131,127,28000,80,102,true)}, ["Plantera"]=new[]{N(132,262,30000,86,86,true)},
 ["Golem"]=new[]{N(133,246,25000,70,70),N(134,245,15000,140,140,true)}, ["Duke Fishron"]=new[]{N(135,370,60000,150,100,true)},
 ["Empress of Light"]=new[]{N(136,636,70000,100,100,true)}, ["Lunatic Cultist"]=new[]{N(137,439,32000,24,50,true)},
 ["Moon Lord"]=new[]{N(138,396,45000,38,56,true),N(139,397,25000,46,66,true),N(140,397,25000,46,66,true),N(141,398,50000,46,66,true)}};
var segment=N(142,135,80000,38,38,false,130); var hand=N(143,36,600,52,52); var arm=N(144,129,9000,52,52); var fist=N(145,247,10000,40,30);
var tentacle=N(146,264,1000,24,24); var mlHand=Terraria.Main.npc[139]; var hungry=N(147,115,240,30,30);
NpcDamageProfile.Snapshot();
// the Eater, head first (the real Eater profile: a chain keeps its budget while only an end dies): 65 segments of 150
int EaterHits(){var life=new int[65];for(int i=0;i<65;i++){var s=N(i,i==0?NPCID.EaterofWorldsHead:i==64?NPCID.EaterofWorldsTail:NPCID.EaterofWorldsBody,150,38,38);
 if(i>0)s.ai[1]=i-1; if(i<64)s.ai[0]=i+1; life[i]=150;}
 int hits=0; for(int i=0;i<65;){NpcDamageProfile.Snapshot();int d=NpcDamageProfile.NormalizedDamage(Terraria.Main.npc[i],10,cfg);if(d<1)return 100000;
 life[i]-=d;hits++;if(life[i]<=0){Terraria.Main.npc[i].active=false;i++;}}
 NpcDamageProfile.Snapshot(); return hits;}
var off=new Dictionary<string,int>(); var on=new Dictionary<string,int>();
cfg.NormalizeBossDamage=false; off["Eater of Worlds"]=EaterHits(); foreach(var kv in pools) off[kv.Key]=kv.Value.Sum(Kill);
cfg.NormalizeBossDamage=true; on["Eater of Worlds"]=EaterHits(); foreach(var kv in pools) on[kv.Key]=kv.Value.Sum(Kill);
Console.WriteLine("CURVE|boss|progression|tier|reach|hits before|effective before|H (target)|factor|hits after|effective after");
float anchor=BossDamageNormalization.AnchorEffectiveHits; Check(Math.Abs(anchor-(100f/3f)/0.6f)<0.01f,"BossNorm anchor = the Eye's 33.3 hits / 0.6");
// lengths with the real conversion (integer hits): a boss may sit one hit per pool under its target, hence the 3 % tolerance
var early=new List<float>(); var done=new List<(BossDamageNormalization.Encounter E,float Len)>();
foreach(var e in B){
 int h0=off[e.Name],h1=on[e.Name]; float e0=h0/e.Reach,e1=h1/e.Reach,hp=BossDamageNormalization.H(e.Progression);
 Console.WriteLine($"CURVE|{e.Name}|{e.Progression}|{e.Tier}|{e.Reach}|{h0}|{e0:0.0}|{hp:0.0}|{e.Factor:0.000}|{h1}|{e1:0.0}");
 int pc=e.Name=="Eater of Worlds"?0:pools[e.Name].Length;
 Check(Math.Abs(h0-e.Hits)<=pc+0.01f,$"BossNorm {e.Name}: the table's hits {e.Hits:0.0} are the real conversion's {h0} (one hit of rounding per pool)");
 Check(e.Factor>0f&&e.Factor<=1f&&Math.Abs(e.Factor-(hp>0f?Math.Min(1f,e.EffectiveHits/hp):1f))<1e-6f,$"BossNorm {e.Name}: factor = min(1, effective / H) = {e.Factor}");
 Check(Math.Abs(e.Goal-hp)<1e-4f&&Math.Abs(e.Normalized-Math.Max(e.EffectiveHits,hp))<1e-3f,$"BossNorm {e.Name}: the cached goal and length are the formula's");
 if(e.Progression<=BossDamageNormalization.KeepThrough){ Check(e.Factor==1f&&h1==h0&&hp==0f,$"BossNorm {e.Name}: pre-Hardmode keeps the base scale ({h0} -> {h1})");
  if(e.Name!="Eater of Worlds"&&e.Name!="Brain of Cthulhu") early.Add(e1); continue; }
 Check(Math.Abs(hp-e.Target)<1e-3f,$"BossNorm {e.Name}: H at its progression is its anchor ({hp:0.000} = {e.Target:0.000})");
 Check(e1>=hp*0.97f,$"BossNorm {e.Name}: effective hits {e1:0.0} reach the target {hp:0.0}");
 Check(e1>=early.Max()*0.97f,$"BossNorm {e.Name}: never shorter than a single pre-Hardmode boss ({e1:0.0} vs {early.Max():0.0})");
 if(e.Factor<1f) Check(Math.Abs(e1-hp)<=hp*0.08f,$"BossNorm {e.Name}: brought to its target, not past it ({e1:0.0} vs {hp:0.0})");
 else Check(e0>=hp*0.999f&&h1==h0,$"BossNorm {e.Name}: factor 1 only above its target, unchanged ({e0:0.0} >= {hp:0.0})");
 done.Add((e,e1));
}
// the target curve: never falls, matches every anchor, flat across the mechanical tier, linear between anchors, the slope and cap past Moon Lord
var tiers=done.GroupBy(x=>x.E.Tier).OrderBy(x=>x.Key).ToList();
Check(tiers.Count==8&&tiers[1].Count()==3&&tiers[1].All(x=>x.E.Progression>=9f&&x.E.Progression<=11f),"BossNorm Hardmode tiers: Queen Slime, the mechanical three, Plantera, Golem, Duke, Empress, Cultist, Moon Lord");
for(int i=1;i<tiers.Count;i++) Check(tiers[i].Min(x=>x.E.Target)>=tiers[i-1].Max(x=>x.E.Target)&&BossDamageNormalization.H(tiers[i].Min(x=>x.E.Progression))>=BossDamageNormalization.H(tiers[i-1].Max(x=>x.E.Progression)),
 $"BossNorm the target of tier {tiers[i].Key} ({tiers[i].Min(x=>x.E.Target):0.0}) is not below tier {tiers[i-1].Key}'s ({tiers[i-1].Max(x=>x.E.Target):0.0})");
for(float p=0f;p<=30f;p+=0.05f) Check(BossDamageNormalization.H(p+0.05f)>=BossDamageNormalization.H(p)-1e-4f,$"BossNorm H never falls at {p:0.00}");
foreach(float p in new[]{9f,9.5f,10f,10.7f,11f}) Check(Math.Abs(BossDamageNormalization.H(p)-86.944f)<1e-3f,$"BossNorm H is flat across the mechanical tier at {p}");
Check(BossDamageNormalization.H(7f)==0f&&BossDamageNormalization.H(3f)==0f&&BossDamageNormalization.H(float.NaN)==0f,"BossNorm H is 0 up to the Wall of Flesh");
Check(Math.Abs(BossDamageNormalization.H(7.5f)-(anchor+64.303f)/2f)<1e-3f&&Math.Abs(BossDamageNormalization.H(8.5f)-(64.303f+86.944f)/2f)<1e-3f
 &&Math.Abs(BossDamageNormalization.H(16f)-(114.980f+127.030f)/2f)<1e-3f&&Math.Abs(BossDamageNormalization.H(12.8f)-98.244f)<1e-3f,"BossNorm H is linear between anchors (G12's 75.62, 98.24, 121.0)");
Check(Math.Abs(BossDamageNormalization.H(20f)-(133.056f+2f*3.0126f))<1e-3f&&Math.Abs(BossDamageNormalization.H(23.5f)-(133.056f+5.5f*3.0126f))<1e-3f
 &&BossDamageNormalization.H(40f)==160f&&BossDamageNormalization.H(26.8f)<160f,"BossNorm past Moon Lord: 3.0126 per step up to the cap 160");
// lengths: every Hardmode boss reaches the target of every earlier tier; the normalized ones (factor < 1) never fall from one tier to the next;
// only the Twins and Moon Lord stay above the curve with factor 1 (coordinator: the Twins' 136 is not copied to later tiers)
foreach(var (e,len) in done) foreach(var (p,_) in done) if(p.Tier<e.Progression)
 Check(len>=p.Goal*0.97f,$"BossNorm {e.Name} ({len:0.0}) is not shorter than {p.Name}'s target ({p.Goal:0.0}) of an earlier tier");
var norm=done.Where(x=>x.E.Factor<1f).ToList();
for(int i=1;i<norm.Count;i++) if(norm[i].E.Tier>norm[i-1].E.Tier) Check(norm[i].Len>=norm[i-1].Len*0.97f,$"BossNorm normalized {norm[i].E.Name} ({norm[i].Len:0.0}) not shorter than {norm[i-1].E.Name} ({norm[i-1].Len:0.0})");
Check(string.Join(",",done.Where(x=>x.E.Factor==1f).Select(x=>x.E.Name))=="The Twins,Moon Lord","BossNorm the Hardmode exceptions above the curve are the Twins and Moon Lord's real fight");
// round 5 (user request 2026-10-15 23:40): Moon Lord is never normalized: every NPC of its fight (core, head, hands, True Eyes) at
// factor exactly 1, the plain boss scale on the core and the part scale on the head and hands, whatever the table says about it
{ var ml=V("Moon Lord"); Check(ml.Fixed&&B.Count(x=>x.Fixed)==1,"BossNorm round 5: Moon Lord is the only Fixed fight");
  foreach(int t in new[]{396,397,398,400}) Check(BossDamageNormalization.IsFixed(t)&&BossDamageNormalization.TryVanilla(t,out float ft)&&ft==1f,$"BossNorm round 5: Moon Lord type {t} fixed at factor 1");
  var mlNpcs=pools["Moon Lord"]; float boss=cfg.FighterToBossDamageScale, part=cfg.FighterToBossPartDamageScale;
  void MoonLordPlain(string when){
   foreach(var n in mlNpcs){ float want=n.type==398?boss:part;
    Check(NpcDamageProfile.BossFactor(n,cfg)==1f&&NpcDamageProfile.DamageScale(n,cfg)==want
     &&NpcDamageProfile.NormalizedDamage(n,10,cfg)==NpcDamageNormalization.Damage(n.lifeMax,10,10,100,want),$"BossNorm round 5 ({when}): Moon Lord {n.type} at the plain scale {want}"); } }
  MoonLordPlain("the table as it is");
  // a future table change that would put Moon Lord far below its target (reach 5, target 1000) leaves it at factor 1
  float reach=ml.Reach, target=ml.Target; ml.Reach=5f; ml.Target=1000f; BossDamageNormalization.Recompute();
  Check(ml.Factor==1f&&BossDamageNormalization.FactorFor(18f,ml.EffectiveHits)<0.1f,"BossNorm round 5: Moon Lord stays at factor 1 even where the curve alone would cut it to < 0.1");
  MoonLordPlain("reach 5, target 1000");
  ml.Reach=reach; ml.Target=target; BossDamageNormalization.Recompute();
  Check(Math.Abs(BossDamageNormalization.H(18f)-133.056f)<1e-3f&&Math.Abs(V("Lunatic Cultist").Factor-0.437f)<0.002f,"BossNorm round 5: the curve and the others back to the table");
  Check(on["Moon Lord"]==off["Moon Lord"]&&on["Moon Lord"]==184,"BossNorm round 5: Moon Lord takes the same 184 hits with the option on or off"); }
// the hybrid's numbers (research G12, section 1)
foreach(var (name,f) in new[]{("Queen Slime",0.691f),("The Twins",1f),("The Destroyer",0.426f),("Skeletron Prime",0.639f),("Plantera",0.476f),("Golem",0.484f),
 ("Duke Fishron",0.626f),("Empress of Light",0.580f),("Lunatic Cultist",0.437f),("Moon Lord",1f)}) Check(Math.Abs(V(name).Factor-f)<0.002f,$"BossNorm {name}: factor {V(name).Factor:0.000} = G12's {f}");
float E(string n,Dictionary<string,int> d)=>d[n]/V(n).Reach;
Check(E("Golem",off)<E("Eye of Cthulhu",off)&&E("The Destroyer",off)<E("Eye of Cthulhu",off),"BossNorm before: Golem and the Destroyer were easier than the Eye");
Check(on["Golem"]>=off["Golem"]*1.9f&&on["The Destroyer"]>=off["The Destroyer"]*2.2f,$"BossNorm Golem {off["Golem"]} -> {on["Golem"]} hits, Destroyer {off["The Destroyer"]} -> {on["The Destroyer"]}");
Check(Math.Abs(E("The Destroyer",on)-E("Skeletron Prime",on))<=E("Skeletron Prime",on)*0.05f,"BossNorm the Destroyer and Prime share the mechanical tier's target");
// the Target column: an anchor raised for Golem lifts every later anchor below it (the curve never falls), not the earlier ones
{ var golem=V("Golem"); golem.Target=200f; BossDamageNormalization.Recompute();
  Check(Math.Abs(BossDamageNormalization.H(13f)-200f)<1e-3f&&BossDamageNormalization.H(14f)>=200f-1e-3f&&BossDamageNormalization.H(17f)>=200f-1e-3f&&Math.Abs(BossDamageNormalization.H(12f)-93.444f)<1e-3f
   &&Math.Abs(golem.Factor-golem.EffectiveHits/200f)<1e-5f,"BossNorm the Target column sets Golem's anchor; later anchors below it are raised to it");
  golem.Target=99.444f; BossDamageNormalization.Recompute(); Check(Math.Abs(BossDamageNormalization.H(13f)-99.444f)<1e-3f&&Math.Abs(BossDamageNormalization.H(14f)-106.455f)<1e-3f,"BossNorm back to the table"); }
// every piece takes its boss's factor (parts, segments), applied once
float g=V("Golem").Factor, pr=V("Skeletron Prime").Factor, pl=V("Plantera").Factor, de=V("The Destroyer").Factor;
foreach(var (n,f,s,name) in new[]{(Terraria.Main.npc[133],g,2f,"Golem head"),(fist,g,2f,"Golem fist"),(Terraria.Main.npc[134],g,3f,"Golem body"),(arm,pr,2f,"Prime saw"),(tentacle,pl,2f,"Plantera tentacle"),
 (segment,de,3f,"Destroyer body segment"),(hand,1f,2f,"Skeletron hand"),(mlHand,1f,2f,"Moon Lord hand"),(hungry,1f,2f,"The Hungry")}){
 Check(Math.Abs(NpcDamageProfile.DamageScale(n,cfg)-s*f)<1e-5f,$"BossNorm {name}: scale {s} x factor {f:0.###}");
 Check(NpcDamageProfile.NormalizedDamage(n,10,cfg)==NpcDamageNormalization.Damage(NpcDamageProfile.LifeMax(n),10,10,cfg.HitsFor(NpcDamageProfile.Category(n)),s*f),"BossNorm once "+name); }
cfg.FighterToBossDamageScale=2; Check(NpcDamageProfile.NormalizedDamage(Terraria.Main.npc[134],10,cfg)==NpcDamageNormalization.Damage(15000,10,10,100,2*g),"BossNorm the boss scale stays the overall multiplier (2 x factor, once)");
cfg.FighterToBossDamageScale=3;
// untouched: minibosses, event bosses, the pillars' set, the Martian Probe, normal enemies, unlisted vanilla bosses, other boss parts
NPCID.Sets.ShouldBeCountedAsBoss[202]=true; NPCID.Sets.DangerThatPreventsOtherDangers[NPCID.MartianProbe]=true;
var untouched=new[]{N(150,NPCID.Mothron,6000,80,50),N(151,NPCID.MartianSaucerCore,10000,120,90,true),N(152,NPCID.Pumpking,26000,100,100),N(153,202,20000,130,270),
 N(154,NPCID.MartianProbe,500,42,72),N(155,100,45,18,40),N(156,101,600,58,42),N(157,103,2800,100,110,true),N(158,NPCID.MartianSaucerTurret,5000,40,16),N(159,NPCID.PirateShipCannon,2000,30,30)};
NpcDamageProfile.Snapshot();
foreach(var n in untouched){ Check(NpcDamageProfile.BossFactor(n,cfg)==1f,"BossNorm untouched factor "+n.type); for(int d=1;d<=30;d++) Check(NpcDamageProfile.NormalizedDamage(n,d,cfg)==Old(n,d),$"BossNorm untouched {n.type} at {d} %"); }
// Off parity: every listed type, parts and segments included, gets exactly the N12 numbers of today
cfg.NormalizeBossDamage=false;
var all=pools.Values.SelectMany(x=>x).Concat(new[]{segment,hand,arm,fist,tentacle,hungry}).Concat(untouched).ToArray();
foreach(var n in all){ Check(NpcDamageProfile.BossFactor(n,cfg)==1f,"BossNorm Off factor 1 "+n.type); for(int d=1;d<=30;d++) Check(NpcDamageProfile.NormalizedDamage(n,d,cfg)==Old(n,d),$"BossNorm Off parity {n.type} at {d} %"); }
foreach(var e in B) Check(on[e.Name]==off[e.Name]||e.Factor<1f,"BossNorm On changes only the bosses with a factor: "+e.Name);
// categories and the boss predicate are the same with the option on or off
foreach(var n in all){ cfg.NormalizeBossDamage=true; var c=NpcDamageProfile.Category(n); bool b=NpcDamageProfile.IsBossOrMiniboss(n); cfg.NormalizeBossDamage=false;
 Check(c==NpcDamageProfile.Category(n)&&b==NpcDamageProfile.IsBossOrMiniboss(n),"BossNorm categories untouched "+n.type); }
cfg.NormalizeBossDamage=true;
// generic mod bosses (no known encounter): one pool, reach 0.9 on the ground (gravity, not segmented), else 0.6; progression, else the life ladder
float Hh(float p)=>BossDamageNormalization.H(p); const float FLY=100f/3f/0.6f, GROUND=100f/3f/0.9f;
var modBoss=N(160,NPCID.Count+5,20000,100,100,true); var modSeg=N(161,NPCID.Count+6,300,30,30,false,160); var modNormal=N(162,NPCID.Count+7,20000,100,100);
var modGround=N(163,NPCID.Count+8,20000,100,100,true,-1,false); var modWormHead=N(164,NPCID.Count+9,20000,40,40,true,164,false); var decoy=N(165,NPCID.Count+10,1,40,40,true);
NpcDamageProfile.Snapshot();
BossDamageNormalization.ProgressionOfModded=null; BossDamageNormalization.LifeMultiplier=null; BossDamageNormalization.KnownOfType=null; BossDamageNormalization.ModdedMiniboss=null;
Check(Math.Abs(NpcDamageProfile.BossFactor(modBoss,cfg)-FLY/Hh(8))<1e-4f,"BossNorm mod flier 20000 life, no progression: Queen Slime's step (8)");
Check(Math.Abs(NpcDamageProfile.BossFactor(modSeg,cfg)-FLY/Hh(8))<1e-4f,"BossNorm a mod boss's segment takes its root's factor");
Check(NpcDamageProfile.BossFactor(modNormal,cfg)==1f&&NpcDamageProfile.NormalizedDamage(modNormal,10,cfg)==Old(modNormal,10),"BossNorm a mod NPC that is not a boss is untouched");
Check(Math.Abs(NpcDamageProfile.BossFactor(modGround,cfg)-GROUND/Hh(8))<1e-4f,"BossNorm a mod ground boss (gravity): reach 0.9");
Check(Math.Abs(NpcDamageProfile.BossFactor(modWormHead,cfg)-FLY/Hh(8))<1e-4f,"BossNorm a mod worm head (realLife on itself) is not a ground boss: 0.6");
BossDamageNormalization.ProgressionOfModded=t=>t==NPCID.Count+5?13f:float.NaN;
Check(Math.Abs(NpcDamageProfile.BossFactor(modBoss,cfg)-FLY/99.444f)<1e-4f,"BossNorm mod flier at Golem's step (13): H(13) with one pool at 0.6");
foreach(var (p,h,what) in new[]{(3f,0f,"pre-Hardmode keeps the base scale"),(8.5f,75.6235f,"between Queen Slime and the mechs"),(10f,86.944f,"inside the mechanical tier"),
 (18f,133.056f,"Moon Lord's step: a one-pool boss, not Moon Lord's four-pool 306"),(22f,133.056f+4f*3.0126f,"past Moon Lord"),(30f,160f,"the cap")}){
 BossDamageNormalization.ProgressionOfModded=t=>p; float want=h>0f?Math.Min(1f,FLY/h):1f;
 Check(Math.Abs(NpcDamageProfile.BossFactor(modBoss,cfg)-want)<1e-4f,$"BossNorm mod flier at {p}: {what} ({NpcDamageProfile.BossFactor(modBoss,cfg):0.0000} vs {want:0.0000})"); }
BossDamageNormalization.ProgressionOfModded=t=>float.NaN; BossDamageNormalization.LifeMultiplier=()=>2f; modBoss.lifeMax=40000; NpcDamageProfile.Snapshot();
Check(Math.Abs(NpcDamageProfile.BossFactor(modBoss,cfg)-FLY/Hh(8))<1e-4f,"BossNorm Expert life 40000 is Classic 20000 on the ladder");
modBoss.lifeMax=1500; NpcDamageProfile.Snapshot(); Check(NpcDamageProfile.BossFactor(modBoss,cfg)==1f,"BossNorm a small mod boss is early (King Slime's step)");
BossDamageNormalization.LifeMultiplier=()=>1f; modBoss.lifeMax=2500000; NpcDamageProfile.Snapshot();
Check(Math.Abs(NpcDamageProfile.BossFactor(modBoss,cfg)-FLY/133.056f)<1e-4f,"BossNorm G12: 2.5M life, unregistered: Moon Lord's step as ONE pool (133), not Moon Lord's real fight (306)");
modBoss.lifeMax=60000; NpcDamageProfile.Snapshot(); Check(Math.Abs(NpcDamageProfile.BossFactor(modBoss,cfg)-FLY/106.455f)<1e-4f,"BossNorm review R1: Duke's Classic life (60000) is Duke's step (14)");
// G12: life-1 decoys never normalized (Calamity's BrainIllusion / FalseBrain), even with a progression; Boss Checklist's minibosses neither
BossDamageNormalization.ProgressionOfModded=t=>13f; NpcDamageProfile.Snapshot();
Check(NpcDamageProfile.BossFactor(decoy,cfg)==1f,"BossNorm a life-1 decoy boss is never normalized");
BossDamageNormalization.ModdedMiniboss=t=>t==NPCID.Count+5; Check(NpcDamageProfile.BossFactor(modBoss,cfg)==1f,"BossNorm a Boss Checklist miniboss is never normalized");
BossDamageNormalization.ModdedMiniboss=null;
var bc=new Dictionary<string,Dictionary<string,object>>{["m"]=new(){["isMiniboss"]=true,["npcIDs"]=new List<int>{901,902}},["b"]=new(){["isBoss"]=true,["isMiniboss"]=false,["npcIDs"]=new List<int>{903}},
 ["bad"]=new(){["isMiniboss"]="yes",["npcIDs"]=new List<int>{904}},["none"]=null};
var minis=BossDamageNormalization.MinibossTypes(bc); Check(minis.SetEquals(new[]{901,902})&&BossDamageNormalization.MinibossTypes("not a dictionary").Count==0,"BossNorm Boss Checklist's miniboss entries, shape mismatches skipped");
// the known mod encounters (Calamity, research G12): synthetic types for every class, the real lookup's shape; one factor per encounter
var known=new Dictionary<int,BossDamageNormalization.Known>(); var typeOf=new Dictionary<string,int>(); int next=NPCID.Count+100;
foreach(var e in BossDamageNormalization.Modded){ int main=-1;
 foreach(var (name,role) in e.Bosses.Select(x=>(x,BossDamageNormalization.ModRole.Boss)).Concat(e.Parts.Select(x=>(x,BossDamageNormalization.ModRole.Part)))){
  int t=next++; typeOf[name]=t; if(main<0)main=t; known[t]=new BossDamageNormalization.Known(e,role,main); } }
BossDamageNormalization.KnownOfType=t=>known.TryGetValue(t,out var k)?k:null; BossDamageNormalization.ProgressionOfModded=t=>float.NaN;
Check(typeOf.Count==BossDamageNormalization.Modded.Sum(e=>e.Bosses.Length+e.Parts.Length)&&typeOf.Count==typeOf.Keys.Distinct().Count(),"BossNorm the known table: every class once");
var dump=new Dictionary<string,int>{["DesertScourgeHead"]=4000,["Crabulon"]=3500,["HiveMind"]=5000,["PerforatorHive"]=4000,["SlimeGodCore"]=420,["Cryogen"]=25000,
 ["BrimstoneElemental"]=30000,["CalamitasClone"]=30000,["Leviathan"]=50000,["Anahita"]=25000,["AstrumAureus"]=75000,["PlaguebringerGoliath"]=70000,["RavagerBody"]=30000,["AstrumDeusHead"]=150000,
 ["ProfanedGuardianCommander"]=80000,["Dragonfolly"]=150000,["Providence"]=250000,["CeaselessVoid"]=50000,["StormWeaverHead"]=825000,["Signus"]=250000,["Polterghast"]=280000,["OldDuke"]=400000,
 ["DevourerofGodsHead"]=750000,["Yharon"]=1000000,["Apollo"]=1000000,["Artemis"]=1000000,["SupremeCalamitas"]=750000,["PrimordialWyrmHead"]=2500000,["THELORDE"]=2500000};
Console.WriteLine("MOD|encounter|progression|kind (reach)|pools that must die|H|factor|hits before|hits after|effective after");
int slot=170;
foreach(var e in BossDamageNormalization.Modded){
 // the pools that must die: Hits / BossPool boss pools of the first boss class (the Exo Mechs: Apollo and Artemis), then the parts (10000 life, Large)
 int bossPools=(int)Math.Round((e.Hits-e.Parts.Length*BossDamageNormalization.PartPool)/BossDamageNormalization.BossPool);
 var fight=new List<NPC>(); slot=170;
 for(int i=0;i<bossPools&&!e.Skip;i++){ string cls=e.Bosses[Math.Min(i,e.Bosses.Length-1)]; if(e.Name=="Exo Mechs") cls=i==0?"Apollo":"Artemis"; fight.Add(N(slot++,typeOf[cls],dump.TryGetValue(cls,out int l)?l:30000,100,100,true)); }
 foreach(string part in e.Parts) fight.Add(N(slot++,typeOf[part],10000,60,60));
 NpcDamageProfile.Snapshot();
 cfg.NormalizeBossDamage=false; int before=fight.Sum(Kill); cfg.NormalizeBossDamage=true; int after=fight.Sum(Kill);
 float hp=e.Skip?0f:Hh(e.Progression), f=e.Skip?1f:BossDamageNormalization.KnownFactor(e,typeOf[e.Bosses[0]]);
 Console.WriteLine($"MOD|{e.Name}|{e.Progression}|{e.Reach}|{(e.Skip?"(never)":$"{bossPools} boss + {e.Parts.Length} parts")}|{hp:0.0}|{f:0.000}|{before}|{after}|{(e.Skip?0f:after/e.Reach):0.0}");
 Check(e.Skip?f==1f:Math.Abs(f-(hp>0f?Math.Min(1f,e.EffectiveHits/hp):1f))<1e-6f,$"BossNorm known {e.Name}: factor = min(1, effective / H)");
 if(!e.Skip&&f<1f) Check(Math.Abs(after/e.Reach-hp)<=hp*0.1f,$"BossNorm known {e.Name}: brought to H ({after/e.Reach:0.0} vs {hp:0.0})");
 // every member, bosses and parts, takes the encounter's factor; parts at the part scale
 foreach(string cls in e.Bosses){ var n=N(199,typeOf[cls],100000,40,40,true); NpcDamageProfile.Snapshot(); Check(NpcDamageProfile.BossFactor(n,cfg)==f,$"BossNorm known {e.Name}: {cls} takes the encounter's factor"); }
 foreach(string cls in e.Parts){ var n=N(199,typeOf[cls],10000,60,60); NpcDamageProfile.Snapshot();
  Check(Math.Abs(NpcDamageProfile.DamageScale(n,cfg)-2f*f)<1e-5f,$"BossNorm known {e.Name}: part {cls} at the part scale x the factor");
  cfg.NormalizeBossDamage=false; Check(NpcDamageProfile.DamageScale(n,cfg)==3f&&NpcDamageProfile.NormalizedDamage(n,10,cfg)==Old(n,10),$"BossNorm Off: part {cls} back to the normal scale"); cfg.NormalizeBossDamage=true; }
 for(int i=170;i<200;i++) Terraria.Main.npc[i].active=false;
}
float KF(string enc)=>BossDamageNormalization.KnownFactor(BossDamageNormalization.Modded.First(x=>x.Name==enc),typeOf[BossDamageNormalization.Modded.First(x=>x.Name==enc).Bosses[0]]);
Check(KF("Desert Scourge")==1f&&KF("Slime God")==1f,"BossNorm pre-Hardmode Calamity bosses keep the base scale");
Check(KF("Leviathan and Anahita")==1f,"BossNorm G12: Leviathan and Anahita, a pair (2 pools), are above H: factor 1");
Check(Math.Abs(KF("Exo Mechs")-(200f/3f/0.5f)/Hh(22.99f))<1e-4f&&KF("Exo Mechs")>0.89f&&KF("Exo Mechs")<0.91f,"BossNorm G12: the Exo Mechs are one encounter (2 pools at 0.5): factor ~0.900");
Check(Math.Abs(KF("Ravager")-(83.333f/0.9f)/124.018f)<1e-3f,"BossNorm G12: Ravager = 5 parts + body like Golem: factor ~0.747");
Check(Math.Abs(KF("Primordial Wyrm")-FLY/Hh(23.5f))<1e-4f,"BossNorm G12: the Primordial Wyrm at its commented 23.5, not the ladder's Moon Lord");
Check(KF("THE LORDE")==1f,"BossNorm THE LORDE is never normalized");
{ var dog=N(190,typeOf["DevourerofGodsHead"],750000,40,40,true,190); var body=N(191,typeOf["DevourerofGodsBody"],760000,40,40,true,190); NpcDamageProfile.Snapshot();
  Check(NpcDamageProfile.BossFactor(body,cfg)==NpcDamageProfile.BossFactor(dog,cfg)&&NpcDamageProfile.VictimKey(body)==NpcDamageProfile.VictimKey(dog),"BossNorm the Devourer's body shares the head's pool and factor"); }
BossDamageNormalization.ProgressionOfModded=t=>t==typeOf["RavagerBody"]?19f:float.NaN;
Check(Math.Abs(KF("Ravager")-(83.333f/0.9f)/Hh(19f))<1e-3f,"BossNorm Boss Checklist's progression wins over the known table's");
BossDamageNormalization.KnownOfType=null; BossDamageNormalization.ProgressionOfModded=null;
{ var lone=N(192,typeOf["RavagerHead"],10000,60,60); NpcDamageProfile.Snapshot(); Check(NpcDamageProfile.DamageScale(lone,cfg)==3f,"BossNorm without the mod's types resolved a part is a normal enemy, as before"); }
// the life ladder, every threshold (just at it: that step; one more: the next), strictly increasing, the in-order vanilla lives on their own step
var lad=BossDamageNormalization.LifeLadder; Check(lad.Length==18,"BossNorm the ladder has the 18 steps");
for(int s=1;s<lad.Length;s++){ double t=Math.Sqrt((double)lad[s-1]*lad[s]); float th=BossDamageNormalization.LifeThreshold(s);
 Check(lad[s]>lad[s-1]&&Math.Abs(th-t)<0.01&&th>lad[s-1]&&th<lad[s],$"BossNorm ladder step {s}: {lad[s-1]} < threshold {th:0} < {lad[s]}");
 Check(BossDamageNormalization.ProgressionFromLife((float)Math.Floor(t))==s&&BossDamageNormalization.ProgressionFromLife((float)Math.Floor(t)+1f)==s+1,$"BossNorm ladder step {s}: up to {t:0}, then step {s+1}"); }
Check(BossDamageNormalization.ProgressionFromLife(0)==1f&&BossDamageNormalization.ProgressionFromLife(-5)==1f&&BossDamageNormalization.ProgressionFromLife(1e9f)==18f,"BossNorm ladder ends");
foreach(var (life,step,name) in new[]{(2000,1,"King Slime"),(2800,2,"Eye"),(3400,4,"Queen Bee"),(4400,5,"Skeletron"),(7000,6,"Deerclops"),(8000,7,"Wall of Flesh"),(18000,8,"Queen Slime"),
 (43000,9,"the Twins"),(60000,14,"Duke Fishron"),(70000,15,"Empress"),(145000,18,"Moon Lord (all pools)")})
 Check(BossDamageNormalization.ProgressionFromLife(life)==step,$"BossNorm ladder: {name}'s life {life} is step {step}");
Check(BossDamageNormalization.VanillaProgressionOf(245).Progression==13f&&float.IsNaN(BossDamageNormalization.VanillaProgressionOf(1).Progression),"BossNorm bestiary anchors");
cfg.NormalizeBossDamage=false; Check(NpcDamageProfile.BossFactor(modBoss,cfg)==1f,"BossNorm Off: mod boss 1");
BossDamageNormalization.ProgressionOfModded=null; BossDamageNormalization.LifeMultiplier=null; BossDamageNormalization.KnownOfType=null; BossDamageNormalization.ModdedMiniboss=null;
Console.WriteLine("BOSSNORM factors: "+BossDamageNormalization.Describe());
for(int i=0;i<Terraria.Main.maxNPCs;i++) Terraria.Main.npc[i].active=false;
cfg.FighterToNpcDamageScale=1; cfg.FighterToBossDamageScale=1; cfg.FighterToBossPartDamageScale=1;
}
// boss-damage-norm round 4: Boss Rush's boss life per extra fighter (BossRushPlayerLife does ApplyPlayerLife in SetDefaults when
// ScalesWithPlayers). 1-4 fighters x a sample of bosses: the life bar x m, the hits x m with the normalization factor on top, shared-life
// segments through their root, the class of the base life, minions and normal enemies untouched, mod bosses on the ladder by their base
// life, and the Off parity (0 per player).
static void BossRushLife(){
var cfg=HitBridgeConfig.Instance; for(int i=0;i<Terraria.Main.maxNPCs;i++) Terraria.Main.npc[i].active=false;
cfg.FighterToNpcDamageScale=3; cfg.FighterToBossDamageScale=3; cfg.FighterToBossPartDamageScale=2; cfg.NormalizeBossDamage=true;
foreach(var (f,m) in new[]{(1,1f),(2,1.5f),(3,2f),(4,2.5f)}) Check(NpcDamageProfile.PlayerLifeMultiplier(f,0.5f)==m,$"BossRushLife {f} fighter(s): x{m}");
Check(NpcDamageProfile.PlayerLifeMultiplier(4,0f)==1f&&NpcDamageProfile.PlayerLifeMultiplier(4,float.NaN)==1f&&NpcDamageProfile.PlayerLifeMultiplier(4,-1f)==1f
 &&NpcDamageProfile.PlayerLifeMultiplier(0,0.5f)==1f&&NpcDamageProfile.PlayerLifeMultiplier(9,0.5f)==2.5f&&NpcDamageProfile.PlayerLifeMultiplier(3,1f)==3f,"BossRushLife 0 / invalid = off; fighters clamped to 1..4");
var known=new Dictionary<int,BossDamageNormalization.Known>(); var rav=BossDamageNormalization.Modded.First(x=>x.Name=="Ravager");
known[NPCID.Count+50]=new BossDamageNormalization.Known(rav,BossDamageNormalization.ModRole.Boss,NPCID.Count+50); known[NPCID.Count+51]=new BossDamageNormalization.Known(rav,BossDamageNormalization.ModRole.Part,NPCID.Count+50);
BossDamageNormalization.KnownOfType=t=>known.TryGetValue(t,out var k)?k:null; BossDamageNormalization.ProgressionOfModded=t=>t==NPCID.Count+5?13f:float.NaN;
// one build of the sample at m: (name, the pools that must die, the NPC whose bar is shown, whether it scales)
(Dictionary<string,NPC[]> Fights,NPC Segment,NPC Creeper,NPC Zombie,NPC Hungry,NPC LadderBoss) Build(float m){
 int slot=0;
 NPC N(int type,int life,int w,int h,bool boss=false,int realLife=-1){var n=new NPC{whoAmI=slot,type=type,active=true,lifeMax=life,width=w,height=h,boss=boss,realLife=realLife,noGravity=true};
  Terraria.Main.npc[slot++]=n; NpcDamageProfile.ApplyPlayerLife(n,NpcDamageProfile.ScalesWithPlayers(n)?m:1f); return n;}
 var fights=new Dictionary<string,NPC[]>{
  ["King Slime"]=new[]{N(50,2000,98,92,true)}, ["Golem"]=new[]{N(246,25000,70,70),N(245,15000,140,140,true)},
  ["The Twins"]=new[]{N(125,20000,100,110,true),N(126,23000,100,110,true)}, ["Plantera"]=new[]{N(262,30000,86,86,true)},
  ["Moon Lord"]=new[]{N(396,45000,38,56,true),N(397,25000,46,66,true),N(397,25000,46,66,true),N(398,50000,46,66,true)},
  ["Skeletron and a hand"]=new[]{N(35,4400,80,102,true),N(36,600,52,52)},
  ["Mod boss (Golem's step)"]=new[]{N(NPCID.Count+5,50000,100,100,true)},
  ["Ravager (known: body + a part)"]=new[]{N(NPCID.Count+50,30000,100,100,true),N(NPCID.Count+51,10000,60,60)}};
 int headSlot=slot; var head=N(134,80000,38,38,true); fights["The Destroyer"]=new[]{head};
 var segment=N(135,80000,38,38,false,headSlot);
 var creeper=N(267,100,30,30); var zombie=N(100,45,18,40); var hungry=N(115,240,30,30); var ladder=N(NPCID.Count+6,20000,100,100,true);
 NpcDamageProfile.Snapshot();
 return (fights,segment,creeper,zombie,hungry,ladder);}
int Kill(NPC n){int d=NpcDamageProfile.NormalizedDamage(n,10,cfg);return d<1?100000:(NpcDamageProfile.LifeMax(n)+d-1)/d;}
var hits=new Dictionary<float,Dictionary<string,int>>(); var bars=new Dictionary<float,Dictionary<string,int>>(); var poolsOf=new Dictionary<string,int>();
Console.WriteLine("PLAYERS|fight|1 fighter (x1)|2 (x1.5)|3 (x2)|4 (x2.5)");
float[] ms={1f,1.5f,2f,2.5f}; float ladder1=0;
foreach(float m in ms){
 var s=Build(m); foreach(var kv in s.Fights) poolsOf[kv.Key]=kv.Value.Length; hits[m]=s.Fights.ToDictionary(kv=>kv.Key,kv=>kv.Value.Sum(Kill)); bars[m]=s.Fights.ToDictionary(kv=>kv.Key,kv=>kv.Value.Sum(n=>n.lifeMax));
 // a shared-life segment is not scaled itself; it takes the root's bar and the root's hit
 Check(s.Segment.lifeMax==80000&&NpcDamageProfile.LifeMax(s.Segment)==NpcDamageProfile.LifeMax(s.Fights["The Destroyer"][0])&&NpcDamageProfile.PlayerLifeOf(s.Segment)==1f
  &&NpcDamageProfile.NormalizedDamage(s.Segment,10,cfg)==NpcDamageProfile.NormalizedDamage(s.Fights["The Destroyer"][0],10,cfg),$"BossRushLife x{m}: a Destroyer segment takes its head's bar and hit");
 // minions and normal enemies untouched
 foreach(var n in new[]{s.Creeper,s.Zombie}) Check(!NpcDamageProfile.ScalesWithPlayers(n)&&NpcDamageProfile.PlayerLifeOf(n)==1f&&NpcDamageProfile.NormalizedDamage(n,10,cfg)==(n.type==267?120:54),$"BossRushLife x{m}: {n.type} (minion / normal) untouched");
 // The Hungry (a part, 240 life) keeps its Normal class at x2.5 (600 life would be Large): the class of the base life
 Check(NpcDamageProfile.Category(s.Hungry)==NpcDamageNormalization.Category.Normal&&s.Hungry.lifeMax==(int)Math.Round(240*m),$"BossRushLife x{m}: The Hungry keeps its class");
 // the normalization applied on top, the multiplier once: Golem's body
 var body=s.Fights["Golem"][1]; float g=BossDamageNormalization.Of(245).Factor;
 Check(NpcDamageProfile.NormalizedDamage(body,10,cfg)==NpcDamageNormalization.Damage((int)Math.Round(15000*m),10,10,100,3f*g/m),$"BossRushLife x{m}: Golem's body = life x m, scale 3 x factor / m");
 // a mod boss without a progression goes on the ladder by its base life (20000 -> Queen Slime's step), not its scaled life
 float lf=NpcDamageProfile.BossFactor(s.LadderBoss,cfg); if(m==1f) ladder1=lf; Check(Math.Abs(lf-ladder1)<1e-6f,$"BossRushLife x{m}: a mod boss's ladder step comes from its base life");
}
foreach(var name in hits[1f].Keys){
 Console.WriteLine($"PLAYERS|{name}|{hits[1f][name]} hits, {bars[1f][name]} life|{hits[1.5f][name]}, {bars[1.5f][name]}|{hits[2f][name]}, {bars[2f][name]}|{hits[2.5f][name]}, {bars[2.5f][name]}");
 // round 5: Moon Lord's fight keeps its life and hits with any number of fighters
 bool moonLord=name.StartsWith("Moon Lord");
 foreach(float m in ms){ float k=moonLord?1f:m;
  Check(Math.Abs(bars[m][name]-bars[1f][name]*k)<=4,$"BossRushLife {name} x{m}: the bar {bars[m][name]} = {bars[1f][name]} x {k}");
  Check(Math.Abs(hits[m][name]-hits[1f][name]*k)<=poolsOf[name]+1,$"BossRushLife {name} x{m}: hits {hits[m][name]} = {hits[1f][name]} x {k} (one hit of rounding per pool)"); } }
foreach(float m in ms) Check(hits[m]["Moon Lord"]==184&&bars[m]["Moon Lord"]==145000,$"BossRushLife round 5: Moon Lord with {Array.IndexOf(ms,m)+1} fighter(s): 145000 life, 184 hits");
{ var s=Build(2.5f); foreach(var n in s.Fights["Moon Lord"].Append(new NPC{type=400,lifeMax=100,boss=false}))
   Check(!NpcDamageProfile.ScalesWithPlayers(n)&&NpcDamageProfile.PlayerLifeOf(n)==1f,$"BossRushLife round 5: Moon Lord type {n.type} never scaled by the fighters"); }
// Off (0 per player = m 1 everywhere) and outside Boss Rush (the GlobalNPC applies 1): today's numbers, the entry forgotten on a new SetDefaults
{ var s=Build(1f); var n=s.Fights["King Slime"][0]; Check(n.lifeMax==2000&&Kill(n)==34&&NpcDamageProfile.PlayerLifeOf(n)==1f,"BossRushLife Off: King Slime 2000 life, 34 hits");
  NpcDamageProfile.ApplyPlayerLife(n,2.5f); Check(n.lifeMax==5000&&NpcDamageProfile.PlayerLifeOf(n)==2.5f,"BossRushLife x2.5 remembered");
  n.lifeMax=2000; NpcDamageProfile.ApplyPlayerLife(n,1f); Check(NpcDamageProfile.PlayerLifeOf(n)==1f&&n.lifeMax==2000,"BossRushLife a new SetDefaults outside a run forgets it"); }
cfg.NormalizeBossDamage=false;
{ var s=Build(2f); Check(Kill(s.Fights["Golem"][1])==67&&Kill(s.Fights["Golem"][0])==20,"BossRushLife x2 with the normalization off: Golem 2 x (10 + 33.3) = 20 + 67 (450 a hit on 30000)"); }
cfg.NormalizeBossDamage=true;
BossDamageNormalization.KnownOfType=null; BossDamageNormalization.ProgressionOfModded=null;
for(int i=0;i<Terraria.Main.maxNPCs;i++) Terraria.Main.npc[i].active=false;
cfg.FighterToNpcDamageScale=1; cfg.FighterToBossDamageScale=1; cfg.FighterToBossPartDamageScale=1;
}
// boss-hits-debuffs-team: a boss's burn (BossBurn: On Fire 1, Shadowflame 2, Cursed Inferno 3 Melee points a second for 180 ticks) through the
// REAL conversion (NpcDamageProfile.NormalizedDamage, scales 3 / 3 / 2, the normalization on): a share of the pool proportional to the flame;
// with 1-4 fighters in a Boss Rush the same life a second as alone (round 4: the bar x m, a hit takes what it takes alone, so the burn too),
// Moon Lord's fixed factor, a mod boss on the ladder.
static void BossBurnDamage(){
var cfg=HitBridgeConfig.Instance; for(int i=0;i<Terraria.Main.maxNPCs;i++) Terraria.Main.npc[i].active=false; bool wasNorm=cfg.NormalizeBossDamage;
cfg.FighterToNpcDamageScale=3; cfg.FighterToBossDamageScale=3; cfg.FighterToBossPartDamageScale=2; cfg.NormalizeBossDamage=true;
var share=new Dictionary<(string,int),double>(); var alone=new Dictionary<string,(int,int,int)>();
Console.WriteLine("BURN|boss|fighters|life|On Fire 3 s|Shadowflame 3 s|Cursed Inferno 3 s|% of the bar");
foreach(var (f,m) in new[]{(1,1f),(2,1.5f),(3,2f),(4,2.5f)}){
 int slot=0;
 NPC N(int type,int life,int w,int h){var n=new NPC{whoAmI=slot,type=type,active=true,lifeMax=life,width=w,height=h,boss=true,noGravity=true};
  Terraria.Main.npc[slot++]=n; NpcDamageProfile.ApplyPlayerLife(n,m); return n;}
 var bosses=new (string Name,NPC Npc)[]{("King Slime",N(50,2000,98,92)),("Spazmatism",N(126,23000,100,110)),("Moon Lord core",N(398,50000,46,66)),
  ("Moon Lord hand",N(397,25000,46,66)),("mod boss (ladder)",N(NPCID.Count+6,20000,100,100))};
 NpcDamageProfile.Snapshot();
 foreach(var (name,n) in bosses){
  // three seconds of one flame, ticked by BossBurn itself, each second converted as BossBurnNpc converts it
  int Burn(int kind){var b=new BossBurn(); b.Burn(kind,180); int total=0,ticks=0; for(int t=0;t<240;t++){b.Advance(); float d=b.Take(); if(d>0){total+=NpcDamageProfile.NormalizedDamage(n,d,cfg); ticks++;}} return ticks==3?total:-1;}
  int b1=Burn(BossBurn.OnFire), b2=Burn(BossBurn.ShadowFlame), b3=Burn(BossBurn.CursedInferno);
  int one=NpcDamageProfile.NormalizedDamage(n,1,cfg);
  Check(b1==3*one&&b2==3*NpcDamageProfile.NormalizedDamage(n,2,cfg)&&b3==3*NpcDamageProfile.NormalizedDamage(n,3,cfg),$"BossBurn {name} x{m}: three seconds, each NormalizedDamage of its points");
  Check(Math.Abs(b2-2*b1)<=6&&Math.Abs(b3-3*b1)<=9,$"BossBurn {name} x{m}: 1 : 2 : 3 ({b1}, {b2}, {b3})");
  double s=b1/(double)n.lifeMax; share[(name,f)]=s; if(f==1) alone[name]=(b1,b2,b3);
  // the same life a second as alone (at most one point of rounding a second on the scaled bar): never shrunk twice, never x m
  var a=alone[name]; Check(Math.Abs(b1-a.Item1)<=3&&Math.Abs(b2-a.Item2)<=3&&Math.Abs(b3-a.Item3)<=3,$"BossBurn {name} x{m}: the life of a burn as with one fighter ({b1}/{b2}/{b3} vs {a.Item1}/{a.Item2}/{a.Item3})");
  Console.WriteLine($"BURN|{name}|{f}|{n.lifeMax}|{b1}|{b2}|{b3}|{100*s:0.###} / {100*b2/(double)n.lifeMax:0.###} / {100*b3/(double)n.lifeMax:0.###}"); }
 // Moon Lord: its fixed factor from the table (core boss scale 3, hand part scale 2), divided by the fighters' multiplier
 float mlf=BossDamageNormalization.Of(398).Factor;
 Check(NpcDamageProfile.NormalizedDamage(bosses[2].Npc,2,cfg)==NpcDamageNormalization.Damage(bosses[2].Npc.lifeMax,2,10,100,3f*mlf/m),$"BossBurn Moon Lord core x{m}: Shadowflame = 2 points at 3 x its factor {mlf} / {m}");
 Check(NpcDamageProfile.NormalizedDamage(bosses[3].Npc,2,cfg)==NpcDamageNormalization.Damage(bosses[3].Npc.lifeMax,2,10,100,2f*mlf/m),$"BossBurn Moon Lord hand x{m}: Shadowflame = 2 points at the part scale 2 x {mlf} / {m}");
 for(int i=0;i<Terraria.Main.maxNPCs;i++) Terraria.Main.npc[i].active=false;
}
// the default numbers the user will see: a 3 s On Fire is 0.9 % of a pre-Hardmode pool (scale 3, 100 hits, factor 1), Shadowflame 1.8 %, Cursed Inferno 2.7 %
Check(Math.Abs(share[("King Slime",1)]-0.009)<1e-9,"BossBurn King Slime: a 3 s On Fire = 0.9 % of its pool: "+share[("King Slime",1)]);
for(int i=0;i<Terraria.Main.maxNPCs;i++) Terraria.Main.npc[i].active=false;
cfg.FighterToNpcDamageScale=1; cfg.FighterToBossDamageScale=1; cfg.FighterToBossPartDamageScale=1; cfg.NormalizeBossDamage=wasNorm;
}
// g20-pillars-x3: the four Lunar towers. The shield counter is not this formula (NpcEventCredit). While it is up, the 22 enemies
// whose death lowers it take today's hits. Once it is down, each tower's hit is divided by LunarPillarToughness: 3 is a third of
// the damage, and three times the hits when that share is even. Toughness 1 is today. Boss Rush's life divisor and the boss factor
// stay once, on top. The stub's boss set is clear, so boss=true is the boss category; one tower is also checked from the set flag.
static void Pillars(){
var cfg=HitBridgeConfig.Instance; for(int i=0;i<Terraria.Main.maxNPCs;i++) Terraria.Main.npc[i].active=false;
cfg.FighterToNpcDamageScale=3; cfg.FighterToBossDamageScale=3; cfg.FighterToBossPartDamageScale=2; cfg.NormalizeBossDamage=false; cfg.LunarPillarToughness=1f;
int[] towers={NPCID.LunarTowerSolar,NPCID.LunarTowerVortex,NPCID.LunarTowerNebula,NPCID.LunarTowerStardust}; // 517, 422, 507, 493
foreach(int t in towers) Check(NpcDamageProfile.LunarPillar(t),$"Pillars {t} is a Lunar tower");
foreach(int t in new[]{428,413,398,50,0}) Check(!NpcDamageProfile.LunarPillar(t),$"Pillars {t} is not a tower");
Check(NpcDamageProfile.LunarPillarDivisor(517,3f)==3f,"Pillars a tower's divisor at 3 is 3");
foreach(float bad in new[]{1f,0f,-1f,float.NaN,float.PositiveInfinity}) Check(NpcDamageProfile.LunarPillarDivisor(517,bad)==1f,$"Pillars divisor stays 1 at {bad}");
Check(NpcDamageProfile.LunarPillarDivisor(50,3f)==1f&&NpcDamageProfile.LunarPillarDivisor(428,3f)==1f,"Pillars King Slime and the Alien Larva keep divisor 1");
int Plain(NPC n)=>NpcDamageNormalization.Damage(NpcDamageProfile.LifeMax(n),10,10,cfg.HitsFor(NpcDamageProfile.Category(n)),NpcDamageProfile.DamageScale(n,cfg)/NpcDamageProfile.PlayerLifeOf(NpcDamageProfile.Root(n)));
int By(NPC n,float div)=>NpcDamageNormalization.Damage(NpcDamageProfile.LifeMax(n),10,10,cfg.HitsFor(NpcDamageProfile.Category(n)),NpcDamageProfile.DamageScale(n,cfg)/NpcDamageProfile.PlayerLifeOf(NpcDamageProfile.Root(n))/div);
int Kill(NPC n){int d=NpcDamageProfile.NormalizedDamage(n,10,cfg);return d<1?100000:(NpcDamageProfile.LifeMax(n)+d-1)/d;}
int slot=0;
NPC Make(int type,int life,bool boss=false){var n=new NPC{whoAmI=slot,type=type,active=true,lifeMax=life,width=20,height=20,boss=boss};Terraria.Main.npc[slot++]=n;return n;}
void Clear(){slot=0; for(int i=0;i<Terraria.Main.maxNPCs;i++) Terraria.Main.npc[i].active=false;}
// toughness 1 is today (600 a hit, 34 hits). Shield down at 3: 200 a hit, 100 hits. The count is not 34*3.
foreach(int t in towers){
 Clear(); var n=Make(t,20000,true); NpcDamageProfile.Snapshot(); cfg.LunarPillarToughness=1f;
 Check(NpcDamageProfile.DamageScale(n,cfg)==3f&&NpcDamageProfile.NormalizedDamage(n,10,cfg)==600&&Kill(n)==34&&NpcDamageProfile.NormalizedDamage(n,10,cfg)==Plain(n),$"Pillars {t} toughness 1 is today: 600 a hit, 34 hits");
 cfg.LunarPillarToughness=3f;
 Check(NpcDamageProfile.DamageScale(n,cfg)==3f&&NpcDamageProfile.NormalizedDamage(n,10,cfg)==200&&Kill(n)==100&&NpcDamageProfile.NormalizedDamage(n,10,cfg)==By(n,3f),$"Pillars {t} shield down, toughness 3: 200 a hit, 100 hits");
}
// boss scale 1, 30000 life: the hit count itself is exactly three times (100, then 300)
cfg.FighterToBossDamageScale=1f;
foreach(int t in towers){
 Clear(); var n=Make(t,30000,true); NpcDamageProfile.Snapshot(); cfg.LunarPillarToughness=1f; int today=Kill(n);
 Check(NpcDamageProfile.NormalizedDamage(n,10,cfg)==300&&today==100,$"Pillars {t} even share, toughness 1: 100 hits");
 cfg.LunarPillarToughness=3f; Check(NpcDamageProfile.NormalizedDamage(n,10,cfg)==100&&Kill(n)==300,$"Pillars {t} shield down: 3x hits (100 -> 300)");
}
// the boss set, without boss=true: still the boss scale, still the divisor (vanilla counts the towers as bosses)
cfg.FighterToBossDamageScale=3f; cfg.LunarPillarToughness=3f; Clear();
NPCID.Sets.ShouldBeCountedAsBoss[NPCID.LunarTowerSolar]=true; var counted=Make(NPCID.LunarTowerSolar,20000); NpcDamageProfile.Snapshot();
Check(!counted.boss&&NpcDamageProfile.Category(counted)==C.Boss&&NpcDamageProfile.DamageScale(counted,cfg)==3f&&NpcDamageProfile.NormalizedDamage(counted,10,cfg)==200&&NpcDamageProfile.ScalesWithPlayers(counted),"Pillars Solar from the boss set: shield down, 200 a hit, and it scales with Boss Rush");
NPCID.Sets.ShouldBeCountedAsBoss[NPCID.LunarTowerSolar]=false;
// shield up: the 22 deaths that lower a shield (EventFixtures.PillarOf), plus creatures of a pillar that do not, stay on today's hits
cfg.LunarPillarToughness=3f; cfg.FighterToNpcDamageScale=3f; cfg.FighterToBossDamageScale=3f;
var shield=new Dictionary<int,int>{{402,493},{405,493},{407,493},{409,493},{411,493},{412,517},{413,517},{414,517},{415,517},{416,517},{417,517},{418,517},{419,517},{518,517},{420,507},{421,507},{423,507},{424,507},{425,422},{426,422},{427,422},{429,422}};
Check(shield.Count==22,"Pillars the shield fight is the 22 enemies");
foreach(var kv in shield){
 Clear(); var n=Make(kv.Key,400); NpcDamageProfile.Snapshot(); cfg.LunarPillarToughness=1f; int today=NpcDamageProfile.NormalizedDamage(n,10,cfg);
 cfg.LunarPillarToughness=3f;
 Check(!NpcDamageProfile.LunarPillar(kv.Key)&&today==Plain(n)&&NpcDamageProfile.NormalizedDamage(n,10,cfg)==today&&!NpcDamageProfile.ScalesWithPlayers(n),$"Pillars shield up: {kv.Key} lowers {kv.Value} and takes today's hits");
}
foreach(int t in new[]{428,406,408,410,403,404,398,50,0}){
 Clear(); bool boss=t==398||t==50; var n=Make(t,boss?2000:400,boss); NpcDamageProfile.Snapshot(); cfg.LunarPillarToughness=1f; int today=NpcDamageProfile.NormalizedDamage(n,10,cfg);
 cfg.LunarPillarToughness=3f; Check(NpcDamageProfile.NormalizedDamage(n,10,cfg)==today&&today==Plain(n),$"Pillars {t} is not a tower: today's hits at toughness 3");
}
// a hit that already rounds to 1 stays 1; toughness does not keep a hit when every scale is 0
Clear(); var tiny=Make(NPCID.LunarTowerSolar,100,true); NpcDamageProfile.Snapshot();
cfg.LunarPillarToughness=1f; Check(NpcDamageProfile.NormalizedDamage(tiny,0.01f,cfg)==1,"Pillars minimum 1 at toughness 1");
cfg.LunarPillarToughness=3f; Check(NpcDamageProfile.NormalizedDamage(tiny,0.01f,cfg)==1,"Pillars minimum 1 at toughness 3");
cfg.FighterToNpcDamageScale=0; cfg.FighterToBossDamageScale=0; cfg.FighterToBossPartDamageScale=0;
Check(NpcDamageProfile.NormalizedDamage(tiny,10,cfg)==0&&!NpcDamageProfile.AnyDamageScale(cfg),"Pillars toughness is not a damage scale: all three at 0 still deals 0");
cfg.FighterToNpcDamageScale=3; cfg.FighterToBossDamageScale=3; cfg.FighterToBossPartDamageScale=2; cfg.LunarPillarToughness=3f; cfg.NormalizeBossDamage=false;
// Boss Rush's multiplier and the boss factor each stay once. A tower gets both the players' divisor and the toughness; others do not get the toughness.
Clear(); var rush=Make(NPCID.LunarTowerNebula,20000,true); NpcDamageProfile.ApplyPlayerLife(rush,2f); var slime=Make(50,2000,true); NpcDamageProfile.ApplyPlayerLife(slime,2f); NpcDamageProfile.Snapshot();
Check(rush.lifeMax==40000&&NpcDamageProfile.PlayerLifeOf(rush)==2f&&NpcDamageProfile.DamageScale(rush,cfg)==3f
 &&NpcDamageProfile.NormalizedDamage(rush,10,cfg)==NpcDamageNormalization.Damage(40000,10,10,100,3f/2f/3f),"Pillars Boss Rush x2 and toughness 3 both apply once (40000 life, 200 a hit)");
Check(slime.lifeMax==4000&&NpcDamageProfile.NormalizedDamage(slime,10,cfg)==NpcDamageNormalization.Damage(4000,10,10,100,3f/2f),"Pillars Boss Rush on King Slime ignores toughness 3");
cfg.NormalizeBossDamage=true; Clear(); var towerN=Make(NPCID.LunarTowerStardust,20000,true); var golem=Make(245,15000,true); NpcDamageProfile.Snapshot();
float g=BossDamageNormalization.Of(245).Factor;
Check(NpcDamageProfile.BossFactor(towerN,cfg)==1f&&NpcDamageProfile.DamageScale(towerN,cfg)==3f&&NpcDamageProfile.NormalizedDamage(towerN,10,cfg)==200,"Pillars normalization leaves a tower at factor 1, and toughness 3 still deals 200");
Check(g<1f&&Math.Abs(NpcDamageProfile.BossFactor(golem,cfg)-g)<1e-6f&&NpcDamageProfile.NormalizedDamage(golem,10,cfg)==NpcDamageNormalization.Damage(15000,10,10,100,3f*g),"Pillars Golem's normalization is untouched at toughness 3");
cfg.NormalizeBossDamage=false; Clear(); var struck=Make(NPCID.LunarTowerVortex,20000,true); NpcDamageProfile.Strike(struck,10,1);
Check(struck.LastDamage==200&&struck.LastHide,"Pillars Strike deals the divided hit and hides the number");
cfg.LunarPillarToughness=1f; cfg.FighterToNpcDamageScale=1; cfg.FighterToBossDamageScale=1; cfg.FighterToBossPartDamageScale=1;
for(int i=0;i<Terraria.Main.maxNPCs;i++) Terraria.Main.npc[i].active=false;
}}


