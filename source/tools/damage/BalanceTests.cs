// SPDX-License-Identifier: GPL-3.0-or-later
using MeleeTerraria.Common.Combat;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Terraria;
using K=MeleeTerraria.Common.Combat.IncomingKnockbackChoice;
class BalanceTests {
static int count,failed;
static void Check(bool ok,string name){count++;if(!ok){failed++;Console.WriteLine("FAIL "+name);}}
static bool Near(float a,float b)=>Math.Abs(a-b)<0.0001f;
static void Mode(int mode){Terraria.Main.expertMode=mode>=1;Terraria.Main.masterMode=mode==2;}
static int Main(){
var c=HitBridgeConfig.Instance;
var session=new MeleeTerraria.Common.Engine.EngineSession();
session.Humans[2]=true;
foreach(int mode in new[]{0,1,2}){
 Mode(mode);
 foreach(int slot in new[]{0,1,2,3}){
 bool human=HumanBalance.Applies(session,slot);
 Check(human==(slot==0||slot==2),"real role selection "+slot);
 Check(Near(c.Percent(40,human),human?c.Percent(40,true):12.5f),"victim role damage");
 Check(IncomingKnockbackPolicy.Npc(true,false,false,false,false,human?K.None:K.Legacy,K.Legacy,K.Legacy)==(human?1:2),"victim role NPC T10");
 Check(IncomingKnockbackPolicy.Projectile(true,false,false,true,human?K.Normal:K.Legacy)==(human?0:1),"victim role projectile T10");
 var npc=new NPC{whoAmI=80,type=100,lifeMax=45,width=52,height=52,active=true};Terraria.Main.npc[80]=npc;NpcDamageProfile.Snapshot();
 c.ExpertOutgoingDamageScale=c.MasterOutgoingDamageScale=2;
 Check(NpcDamageProfile.NormalizedDamage(npc,10,c,human)==(human&&mode>0?108:54),"attacker role outgoing");
 c.ExpertOutgoingDamageScale=c.MasterOutgoingDamageScale=1;
 }
}
Check(HumanBalance.Applies(null,0)&&!HumanBalance.Applies(null,1),"host human without session");
foreach(int mode in new[]{0,1,2}){
 Mode(mode);
 foreach(int raw in new[]{0,1,7,14,40,150,1000}){
 float d=raw*(mode==1?.75f:mode==2?.6f:1);
 float expected=d==0?0:Math.Max(1,25*d/(d+40));
 Check(Near(c.Percent(raw,true),expected),$"incoming once {mode}/{raw}");
 Check(Near(c.Percent(raw),raw==0?0:Math.Max(1,25f*raw/(raw+40))),"environment unchanged");
 }
 // hotfix-bossrush item 2: a boss takes x3 by default (Damage To Bosses And Minibosses 3, was 1): 2800 x 0.01 x 3 = 84 (was 28); parts keep x2
 foreach(var (type,life,boss,expected) in new[]{(100,45,false,54),(101,2800,true,84),(Terraria.ID.NPCID.SkeletronHand,600,false,60)}){
 var n=new NPC{whoAmI=80,type=type,lifeMax=life,width=52,height=52,boss=boss,active=true};Terraria.Main.npc[80]=n;
 NpcDamageProfile.Snapshot();
 Check(NpcDamageProfile.NormalizedDamage(n,10,c)==expected,"default native conversion");
 NpcDamageProfile.Strike(n,10,1);Check(n.LastDamage==expected,"default fallback conversion");
 c.ExpertOutgoingDamageScale=2;c.MasterOutgoingDamageScale=3;
 int want=expected*(mode==0?1:mode==1?2:3);
 Check(NpcDamageProfile.NormalizedDamage(n,10,c)==want,"outgoing not compounded");
 NpcDamageProfile.Strike(n,10,1);Check(n.LastDamage==want,"fallback outgoing once");
 c.ExpertOutgoingDamageScale=c.MasterOutgoingDamageScale=0;
 Check(NpcDamageProfile.NormalizedDamage(n,10,c)==(mode==0?expected:0),"zero only selected difficulty");
 c.ExpertOutgoingDamageScale=c.MasterOutgoingDamageScale=1;
 }
}
foreach(var damages in new[]{new[]{14,28,42},new[]{40,64,96},new[]{15,30,45},new[]{20,44,66}}){
 Mode(0);float classic=c.Percent(damages[0],true);Mode(1);float expert=c.Percent(damages[1],true);Mode(2);float master=c.Percent(damages[2],true);
 Check(classic<expert&&expert<master,"sample Classic < Expert < Master");
}
Mode(2);c.MasterIncomingDamageScale=float.NaN;Check(Near(c.Percent(40,true),12.5f),"invalid scale safe fallback");c.MasterIncomingDamageScale=0;Check(c.Percent(40,true)==0,"zero no minimum hit");c.MasterIncomingDamageScale=.6f;
Mode(0);c.ExpertIncomingDamageScale=0;c.MasterIncomingDamageScale=0;Check(Near(c.Percent(40,true),12.5f),"Classic ignores new config");
foreach(K choice in Enum.GetValues<K>()){
 int resolved=choice==K.None?1:choice==K.Light?2:choice==K.Legacy?2:0;
 Check(IncomingKnockbackPolicy.Npc(true,false,false,false,false,choice,K.Legacy,K.Legacy)==resolved,"option off keeps the choice "+choice);
 Check(IncomingKnockbackPolicy.Npc(true,false,false,false,true,choice,K.Legacy,K.Legacy)==0,"option on with a live anchor uses Normal "+choice);
 Check(IncomingKnockbackPolicy.Npc(false,false,false,false,false,choice,choice,choice)==0,"master off "+choice);
 Check(IncomingKnockbackPolicy.Npc(true,false,false,true,false,choice,choice,choice)==0,"type override "+choice);
 int ranked=choice==K.None?1:choice==K.Light?2:0;
 Check(IncomingKnockbackPolicy.Npc(true,true,false,false,false,K.Legacy,choice,K.Legacy)==ranked&&IncomingKnockbackPolicy.Npc(true,true,false,false,true,K.Legacy,choice,K.Legacy)==ranked,"boss choice with or without the anchor option "+choice);
 Check(IncomingKnockbackPolicy.Npc(true,true,true,false,false,K.Legacy,K.None,choice)==ranked&&IncomingKnockbackPolicy.Npc(true,true,true,false,true,K.Legacy,K.None,choice)==ranked,"miniboss before boss with or without the anchor option "+choice);
 foreach(bool small in new[]{false,true}){
 int want=choice==K.Legacy?(small?1:0):ranked;
 Check(IncomingKnockbackPolicy.Projectile(true,false,false,small,choice)==want,"projectile choice "+choice);
 Check(IncomingKnockbackPolicy.Projectile(true,true,true,small,choice)==0,"strong wins conflict");
 Check(IncomingKnockbackPolicy.Projectile(true,false,true,small,choice)==1,"weak wins category");
 Check(IncomingKnockbackPolicy.Projectile(false,false,false,small,choice)==0,"projectile disabled");
 }
}
Check(IncomingKnockbackPolicy.Resolve((K)999,2)==2,"unknown enum uses legacy");
Check((int)K.Normal==0&&(int)K.None==1&&(int)K.Light==2,"old ordinals unchanged");
Check(!SmashKnockbackPolicy.OptionActs(true,true,false,2,false),"menus not live");
Check(!SmashKnockbackPolicy.OptionActs(true,false,false,2,true),"exploration not Smash");
Check(!SmashKnockbackPolicy.OptionActs(true,true,true,2,true),"stamina excluded");
var settings=new JsonSerializerSettings{DefaultValueHandling=DefaultValueHandling.Populate,Converters={new StringEnumConverter()}};
HitBridgeConfig legacy=null; string boom="";
try { legacy=JsonConvert.DeserializeObject<HitBridgeConfig>("{\"FighterToNpcDamageScale\":5,\"EnableKnockbackWhenSmashMode\":true,\"NpcKnockbackScale\":3}",settings); }
catch (Exception e) { boom=e.GetType().Name; }
if (legacy==null) legacy=new HitBridgeConfig();
var legacyAdv=JsonConvert.DeserializeObject<HitBridgeAdvancedConfig>("{}",settings);
Check(boom==""&&legacyAdv.NormalEnemyKnockback==K.Legacy&&legacyAdv.ProjectileKnockback==K.Legacy&&legacyAdv.ExpertIncomingDamageScale==.75f,"old config missing fields (the moved options are read on the Advanced page; the shared instance is not used because earlier checks change it)");
Check(boom==""&&legacy.FighterToNpcDamageScale==5&&legacy.NpcKnockbackScale==3&&legacy.FullMeleeKnockbackWithAnchor&&new HitBridgeConfig().FullMeleeKnockbackWithAnchor,"old EnableKnockbackWhenSmashMode true is ignored and does not throw; the anchor option defaults on (the override lists moved to HitBridgeAdvancedConfig: ConfigTests covers them)");
var ignoredOff=JsonConvert.DeserializeObject<HitBridgeConfig>("{\"EnableKnockbackWhenSmashMode\":false}",settings);
var explicitOff=JsonConvert.DeserializeObject<HitBridgeConfig>("{\"FullMeleeKnockbackWithAnchor\":false,\"EnableKnockbackWhenSmashMode\":true}",settings);
Check(ignoredOff!=null&&ignoredOff.FullMeleeKnockbackWithAnchor&&explicitOff!=null&&!explicitOff.FullMeleeKnockbackWithAnchor,"a saved EnableKnockbackWhenSmashMode false is ignored; an explicit FullMeleeKnockbackWithAnchor false stays off");
Check(JsonConvert.DeserializeObject<HitBridgeAdvancedConfig>("{\"ProjectileKnockback\":1}",settings).ProjectileKnockback==K.None,"numeric legacy None preserved (ProjectileKnockback lives on the Advanced page)");
foreach(K k in Enum.GetValues<K>()){
 var adv=new HitBridgeAdvancedConfig{ProjectileKnockback=k};
 var round=JsonConvert.DeserializeObject<HitBridgeAdvancedConfig>(JsonConvert.SerializeObject(adv,settings),settings);
 var roundGeneral=JsonConvert.DeserializeObject<HitBridgeConfig>(JsonConvert.SerializeObject(legacy,settings),settings);
 Check(round.ProjectileKnockback==k&&roundGeneral.FighterToNpcDamageScale==5,"JSON roundtrip "+k);
}
c.ExpertIncomingDamageScale=.75f;c.MasterIncomingDamageScale=.6f;
Terraria.Main.GameModeInfo.IsJourneyMode=true;
float previous=0;
for(int raw=7;raw<=42;raw++){
 float slider=raw/14f;
 Terraria.GameContent.Creative.CreativePowerManager.Instance.GetPower<Terraria.GameContent.Creative.CreativePowers.DifficultySliderPower>().StrengthMultiplierToGiveNPCs=slider;
 float value=c.Percent(raw,true);
 Check(value>previous,"Journey monotonic default curve "+slider);previous=value;
}
Terraria.Main.GameModeInfo.IsJourneyMode=false;
Mode(0);Console.WriteLine($"BALANCE TESTS {count-failed}/{count}, failures {failed}");return failed==0?0:1;
}}
