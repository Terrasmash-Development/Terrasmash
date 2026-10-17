// SPDX-License-Identifier: GPL-3.0-or-later
using MeleeTerraria.Common.Combat;
class MeasureBalance {
static void Main() {
Console.WriteLine("SYNTHETIC MEASUREMENT: fixed 10% move, one landed hit/second, no AI, no damage variance, one player");
Console.WriteLine("NPC|Mode|HP|Raw incoming|Defense (ignored)|Category|Scale|Outgoing=DPS|Hits=seconds|Incoming old|Proposed");
foreach(var f in new[]{
 ("Blue Slime",new[]{25,50,75},new[]{7,14,21},2,32,24,false,3f),
 ("Zombie",new[]{45,90,135},new[]{14,28,42},6,18,40,false,3f),
 ("King Slime",new[]{2000,2800,3570},new[]{40,64,96},10,98,92,true,1f),
 ("Eye first phase",new[]{2800,3640,4641},new[]{15,30,45},12,100,110,true,1f),
 ("Skeletron hand",new[]{600,1560,1989},new[]{20,44,66},14,52,52,false,2f),
 ("Threshold fixture (not vanilla stats)",new[]{240,480,720},new[]{30,60,90},10,30,30,false,3f)})
for(int m=0;m<3;m++) {
var c=NpcDamageNormalization.Classify(f.Item7,false,false,f.Item2[m],f.Item5,f.Item6);
float hits=c==NpcDamageNormalization.Category.Boss?100:c==NpcDamageNormalization.Category.Large?20:2.5f;
int d=NpcDamageNormalization.Damage(f.Item2[m],10,10,hits,f.Item8);
Terraria.Main.expertMode=m>=1;Terraria.Main.masterMode=m==2;
var cfg=HitBridgeConfig.Instance;
float raw=f.Item3[m], proposed=cfg.Percent(f.Item3[m],true);
Console.WriteLine($"{f.Item1}|{new[]{"Classic","Expert","Master"}[m]}|{f.Item2[m]}|{raw}|{f.Item4}|{c}|{f.Item8}|{d}|{Math.Ceiling((double)f.Item2[m]/d)}|{25*raw/(raw+40):F4}|{proposed:F4}");
}
Console.WriteLine("Journey zombie illustration: slider|HP|raw|effective flags|incoming old|proposed");
Terraria.Main.GameModeInfo.IsJourneyMode=true;
foreach(float slider in new[]{.5f,1f,1.5f,2f,2.5f,3f}) {
 Terraria.GameContent.Creative.CreativePowerManager.Instance.GetPower<Terraria.GameContent.Creative.CreativePowers.DifficultySliderPower>().StrengthMultiplierToGiveNPCs=slider;
 Terraria.Main.expertMode=slider>=2;Terraria.Main.masterMode=slider>=3;
 int hp=(int)(45*slider),raw=(int)(14*slider);
 var cfg=HitBridgeConfig.Instance;
 Console.WriteLine($"Journey|{slider}|{hp}|{raw}|{Terraria.Main.expertMode}/{Terraria.Main.masterMode}|{cfg.Percent(raw):F4}|{cfg.Percent(raw,true):F4}");
}
Console.WriteLine("MEASUREMENT TEST complete; fixture inputs are explicit, not a running game's NPC stats.");
}}
