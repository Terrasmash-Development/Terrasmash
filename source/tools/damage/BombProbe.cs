// SPDX-License-Identifier: GPL-3.0-or-later
using MeleeTerraria.Common.Engine;
using MeleeTerraria.Common.Physics;
static class Probe {
 static int Main(string[] a) {
 if(!MeleeCore.TryLoad(a[0],out var why)) throw new Exception(why);
 MeleeCore.SetVerbose(0);
 if(MeleeCore.Reset()<0 || MeleeCore.Handshake(2)<0 || MeleeCore.Init(a[1])<0) throw new Exception(MeleeCore.LastError());
 HitBridgeNative.TryBind();
 var cells=new TileCell[100,30]; for(int x=0;x<100;x++) for(int y=24;y<30;y++) cells[x,y]=TileCell.Solid;
 var mesh=TileCollision.Build(cells,1000,300, (1000+50)*16,(300+24)*16,out _);
 if(MeleeCore.LoadCollision(mesh)<0 || MeleeCore.SetSlot(0,6,0,20,1)<0 || MeleeCore.CreateFighters()<0) throw new Exception(MeleeCore.LastError());
 var pads=new MtbPad[1]; var hb=new MtbHitbox[64]; string last=""; uint impact=0; bool renewed=false; int note=-999;
 for(int f=0;f<500;f++) { pads[0]= f==200 ? new MtbPad{Buttons=0x200,StickY=-1} : f==260 ? new MtbPad{Buttons=0x100,StickX=1} : default;
 MeleeCore.StepPads(pads,1); MeleeCore.ReadState(out var state);
 int n=HitBridgeNative.ReadItemHitboxes(HitBridgeNative.AllItems,hb);
 if(n>0){ if(f==266) { impact=hb[0].Activation; if(a.Length>2) { note=NativeItems.NoteHitNpc(hb[0].ItemUid,hb[0].Damage,hb[0].PosX+1,hb[0].PosY); Console.WriteLine("NOTE="+note); }} if(f>266 && hb[0].Damage==4 && hb[0].Activation!=impact) renewed=true;string s=string.Join(";",hb.Take(Math.Min(n,64)).Select(h=>$"uid={h.ItemUid} i={h.Index} grp={h.Group} act={h.Activation} dmg={h.Damage} r={h.Radius} flags={h.Flags} atk={h.AttackInstance}")); if(s!=last){Console.WriteLine($"f={f} {s}");last=s;}}
 }
 bool ok=renewed && (a.Length<3 || note==1); Console.WriteLine($"BOMB TEST renewed={renewed}, note={note}, PASS={ok}"); return ok?0:1; }
}


