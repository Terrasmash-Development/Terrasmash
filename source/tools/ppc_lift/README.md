# ppc_lift: Gecko / PowerPC → C for the x64 port (prototype)

Own code of the mod (agent:ppc-lifter, 2026-10-10). Read-only over the inputs; nothing of the game ships here.
Design, results and limits: `docs/PPC_LIFT.md`.

```
python -I tools/ppc_lift/lift.py --ini <GALE01r2.ini> --dol <main.dol> --src <melee-pc root> \
    --symbols <symbols.txt> [--link <melee.link>] --cache <dir> --out <dir> [--all-required] [8008653C ...]
```

Inputs (all read only):

| input | what it gives | where it comes from |
|---|---|---|
| the Gecko `.ini` | the C2 blocks and 04 writes (hook address, words) | the lab's `GALE01r2.ini` (Slippi) |
| `main.dol` | the retail instruction at each hook, the function's prologue/flow, the r2/r13 bases, float constants | the user's own disc; the copy an earlier agent extracted with its `ppc.py extract` (`scratchpad\verify-engine-fire\`), read only, never written, never shipped |
| the port tree (`src/`) | names and prototypes (`/* 0D4CE8 */ void ftCo_DeadUpFall_Phys(...)`), GameCube offsets of every field (`/* fp+1830 */`, `/* +2C */`, `xDA8_short`), enums, `#define` bits, the `.c` bodies for the anchor | `~/melee-pc/src` (the decomp as the port carries it) |
| `symbols.txt` | function sizes (which function contains a hook), `.sdata`/`.sdata2` objects, static scope | doldecomp/melee `config/GALE01/symbols.txt` (public text) |
| `melee.link` (optional) | the names MexTK links fighter code against | akaneia/m-ex (public text) |

Outputs, per code, in `<out>/<hook>_<name>.md` (+ `.c`): disassembly, the registers at the hook (two independent
sources: the retail function's flow and the shape of the block's own accesses), the generated C, the exits and the
retail instructions the block replaces, the anchor candidates in the decomp's `.c`, the REVIEW list and the counts.
`<out>/summary.md` is the table.

Modules (`ppc_lift/`): `ppcdec.py` decoder, `dol.py` DOL reader, `gecko.py` ini reader, `symbols.py` names,
`layout.py` GameCube layouts from the headers, `context.py` registers at the hook, `anchor.py` the C statement,
`lifter.py` the symbolic execution and structuring. The first run builds `<cache>/syms.pkl` and `layouts.pkl`
(a few minutes over the WSL share); later runs take seconds.
