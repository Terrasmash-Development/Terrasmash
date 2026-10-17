# SPDX-License-Identifier: GPL-3.0-or-later
# Task ans-bossrush (v2.1 .. R2): negative controls. Each mutant is one deliberate bug in a COPY of a worktree file; the suite is
# compiled against that copy (-p:BossRushDir / StaminaFile / ReaderFile, or the BOSSRUSH_BUILDTXT environment variable) and must
# FAIL (exit 1, or a crash of the suite). The worktree itself is never touched.
# Usage: powershell -File mutants.ps1   -> results in mutants\results.txt (one line per mutant) and mutants\M*.log
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$src = Join-Path $here '..\..\Common\BossRush'
$terrasmash = Join-Path $here '..\..\Common\Terrasmash'
$buildTxt = Join-Path $here '..\..\build.txt'
$out = Join-Path $here 'mutants'
New-Item -ItemType Directory -Force $out | Out-Null
$mutants = @(
  @{ Id = 'M1'; File = 'BossRushRules.cs'; What = 'the default mode becomes Stamina';            From = 'DefaultMode = BossRushMode.Stock;';                     To = 'DefaultMode = BossRushMode.Stamina;' },
  @{ Id = 'M2'; File = 'BossRushRules.cs'; What = 'Stamina ignores the 0 HP KO (StaminaDead)';    From = 'bool down = staminaDead || playerState == StateEliminated'; To = 'bool down = playerState == StateEliminated' },
  @{ Id = 'M3'; File = 'BossRushRules.cs'; What = 'Regain All gives nothing back';                From = '=> regain < 0 ? Math.Max(1, stock) :';                   To = '=> regain < 0 ? lives :' },
  @{ Id = 'M4'; File = 'BossRushRules.cs'; What = 'no two lives are ever comparable (no coin)';    From = 'return hi <= lo * (1.0 + t) + 1e-9;';                     To = 'return false;' },
  @{ Id = 'M5'; File = 'BossRushRules.cs'; What = 'Stock: a lost stock never "comes back"';        From = 'bool comingBack = !@out && playerState == StateDead;';    To = 'bool comingBack = false;' },
  @{ Id = 'M6'; File = 'BossRushRules.cs'; What = 'the v2 save keeps Regain 1 (no migration)';     From = '=> version >= 2 && hasRegain ? saved : DefaultRegain;';    To = '=> hasRegain ? saved : DefaultRegain;' },
  @{ Id = 'M7'; File = 'BossRushMenu.cs';  What = 'the Mode bar never reaches Stamina';            From = 'Rules.Mode = Rules.Stamina ? BossRushMode.Stock : BossRushMode.Stamina;'; To = 'Rules.Mode = BossRushMode.Stock;' },
  @{ Id = 'M8'; File = 'BossRushRules.cs'; What = 'a detected progression is ignored (everything by life)'; From = 'if (m.HasProgression)'; To = 'if (false)' },
  @{ Id = 'M9'; File = 'BossRushRules.cs'; What = 'an equal progression puts the mod boss before Terraria (v2.3 says Terraria first)'; From = 'equal[at].Add(p);'; To = 'before[at].Add(p);' },
  @{ Id = 'M10'; File = 'ModdedBosses.cs'; What = 'the bestiary order places a mod type before its vanilla neighbour'; From = 'Progression = v.Progression + 0.5f'; To = 'Progression = v.Progression - 0.5f' },
  @{ Id = 'M11'; File = 'ModdedBosses.cs'; What = 'Boss Checklist mini-bosses are read as bosses'; From = 'if (e.TryGetValue("isBoss", out object isBoss) && isBoss is bool b && !b)'; To = 'if (false)' },
  @{ Id = 'M12'; File = 'BossRushRules.cs'; What = 'the coin loser is dropped instead of fighting right after'; From = 'if (paired >= 0 && terrariaFirst) Emit(competitors[i][paired]);'; To = 'if (false) Emit(competitors[i][paired]);' },
  @{ Id = 'M13'; File = 'BossRushMenu.cs'; What = 'the Boss Checklist tip shows even without mod bosses'; From = 'public bool ShowTip => HasModSections && !string.IsNullOrEmpty(Tip);'; To = 'public bool ShowTip => !string.IsNullOrEmpty(Tip);' },
  @{ Id = 'M14'; File = 'build.txt'; What = 'build.txt loses the Boss Checklist weak reference'; From = 'weakReferences = BossChecklist'; To = 'weakReferences = ' },
  @{ Id = 'M15'; File = 'WorldJournal.cs'; What = 'R2-1: PostWorldLoad never applies the journal'; From = 'T r = Pending;'; To = 'T r = null;' },
  @{ Id = 'M16'; File = 'TerrasmashModes.cs'; What = 'R2-2: a Boss Rush plays the configured stamina HP, not 150'; From = '=> mode == TerrasmashMode.BossRush ? StaminaHpDefault :'; To = '=> false ? StaminaHpDefault :' },
  @{ Id = 'M17'; File = 'ArenaFloor.cs'; What = 'R2-6: a floor cell may touch original terrain'; From = 'if (!w.IsEmpty(nx, ny) && !w.IsArena(nx, ny))'; To = 'if (false)' },
  @{ Id = 'M18'; File = 'ArenaFloor.cs'; What = 'R2-6: an actuated empty cell counts as default'; From = '&& !c.IsActuated && !c.HasActuator'; To = '&& !c.HasActuator' },
  @{ Id = 'M19'; File = 'ArenaFloor.cs'; What = 'R2-4: the visible rectangle ignores the camera bounds'; From = 'camHalfWidth + viewW * 0.5f, camBelow + viewH * 0.5f'; To = 'viewW * 0.5f, viewH * 0.5f' },
  @{ Id = 'M20'; File = 'BossFleeRules.cs'; What = 'R2-3: Deerclops gets the 4000 px net instead of its 2400 px exit'; From = 'BossRushRoster.Deerclops => new ExitRule(DistanceMetric.Euclidean, DeerclopsExitPx,'; To = 'BossRushRoster.Deerclops => new ExitRule(DistanceMetric.Euclidean, DefaultExitPx,' },
  @{ Id = 'M21'; File = 'BossRushRules.cs'; What = 'R3-4: an unpaired competitor with a higher life is put before the pair'; From = 'foreach (Placement p in competitors[i]) if (!p.Coin && p.Key < stepKey) Emit(p);'; To = 'foreach (Placement p in competitors[i]) if (!p.Coin) Emit(p);' },
  @{ Id = 'M22'; File = 'FloorCellReader.cs'; What = 'R2-6: the real reader ignores the yellow wire'; From = 'YellowWire = t.YellowWire,'; To = 'YellowWire = false,' },
  @{ Id = 'M23'; File = 'BossFleeRules.cs'; What = 'R2-3: a re-summoned core comes back with full life'; From = '=> rememberedLife <= 0 ? lifeMax : Math.Clamp(rememberedLife, 1, Math.Max(1, lifeMax));'; To = '=> lifeMax;' },
  @{ Id = 'M24'; File = 'BossFleeRules.cs'; What = 'R3-1: Golem measured Euclidean instead of Manhattan'; From = 'BossRushRoster.Golem or BossRushRoster.GolemHead or BossRushRoster.GolemHeadFree => new ExitRule(DistanceMetric.Manhattan,'; To = 'BossRushRoster.Golem or BossRushRoster.GolemHead or BossRushRoster.GolemHeadFree => new ExitRule(DistanceMetric.Euclidean,' },
  @{ Id = 'M25'; File = 'BossFleeRules.cs'; What = 'R3-1: the leash acts only AT the exit (no margin)'; From = 'public float TriggerPx => ExitPx - ExitMarginPx;'; To = 'public float TriggerPx => ExitPx;' },
  @{ Id = 'M26'; File = 'BossFleeRules.cs'; What = 'R3-2: the relocation never checks the destination (into solid tiles)'; From = 'if (isFree(x, y))'; To = 'if (true)' },
  @{ Id = 'M27'; File = 'BossRushRules.cs'; What = 'R3-4: every unpaired competitor goes after the pair whatever its life'; From = 'bool after = p.Stage.LifeMax > step.LifeMax;'; To = 'bool after = true;' },
  @{ Id = 'M28'; File = 'ArenaFloor.cs'; What = 'R3-5: a residual TileType without a tile counts as default'; From = '=> !c.HasTile && c.TileType == 0 && c.WallType == 0'; To = '=> !c.HasTile && c.WallType == 0' },
  @{ Id = 'M29'; File = 'FloorCellReader.cs'; What = 'R3-5: the reset forgets the type (ClearTile-like)'; From = 'public static void ResetToDefault(Tile t)
		{
			t.HasTile = false;
			t.TileType = 0;'; To = 'public static void ResetToDefault(Tile t)
		{
			t.HasTile = false;' },
  @{ Id = 'M30'; File = 'BossFleeRules.cs'; What = 'R3-3: several of a type get the last exact life instead of the fraction'; From = 'if (count == 1)'; To = 'if (count >= 1)' },
  @{ Id = 'M31'; File = 'BossFleeRules.cs'; What = 'R4-1: only the first (core) box of the family is checked'; From = 'for (int i = 0; i < family.Count; i++)'; To = 'for (int i = 0; i < Math.Min(1, family.Count); i++)' },
  @{ Id = 'M32'; File = 'BossFleeRules.cs'; What = 'R4-2: arrivals beyond the living count are restored too (a destroyed hand comes back)'; From = 'if (arrivalIndex < Math.Max(0, aliveCount))'; To = 'if (true)' },
  @{ Id = 'M33'; File = 'BossFleeRules.cs'; What = 'R4-2: a destroyed part comes back with 1 HP instead of staying dead'; From = 'fate = core ? ArrivalFate.AsGoodAsDead : ArrivalFate.Despawn;'; To = 'fate = ArrivalFate.AsGoodAsDead;' },
  @{ Id = 'M34'; File = 'BossFleeRules.cs'; What = 'R4-2: a type with nobody alive keeps its last numbers (a destroyed unique limb comes back with its last live HP; the first partial edit)'; From = 'm.Count = pending; m.SumLife = pendingLife; m.SumMax = pendingMax; m.LastExact = m.BaselineExact;   // only arrivals still pending survive an empty observation'; To = '/* the last numbers are kept */' },
  @{ Id = 'M35'; File = 'BossFleeRules.cs'; What = 'R4-2: the flight tick is recorded (the parts that deactivate with the core look destroyed)'; From = '=> coresGoneWithoutDeath > 0 && coresActive <= 0;'; To = '=> false;' },
  @{ Id = 'M36'; File = 'BossFleeRules.cs'; What = 'R4-2: spawns are judged for the rest of the fight, not only inside the restart window'; From = 'public bool Judging(long tick, int retries) => retries > 0 && (_thawAt < 0 || tick < _thawAt);'; To = 'public bool Judging(long tick, int retries) => retries > 0;' },
  @{ Id = 'M37'; File = 'BossFleeRules.cs'; What = 'R4-2: the memory keeps observing while the restarted stage is not Active (the empty Prepare world erases it)'; From = 'if (!stageActive)'; To = 'if (false)' },
  @{ Id = 'M38'; File = 'BossFleeRules.cs'; What = 'R4-2: a killed core counts as gone (a win looks like a flight)'; From = 'else if (!killed)'; To = 'else' },
  @{ Id = 'M39'; File = 'BossFleeRules.cs'; What = 'R4-2: a restart does not count its arrivals from zero (the second flight judges every arrival as beyond the survivors)'; From = 'm.Arrived = 0;'; To = 'm.Arrived += 0;' },
  @{ Id = 'M40'; File = 'BossFleeRules.cs'; What = 'R4-2: no grace after Active (the memory is re-observed while the family is still arriving)'; From = '_pending = tick < _thawAt;'; To = '_pending = false;' },
  @{ Id = 'M41'; File = 'BossFleeRules.cs'; What = 'R4-2: a type is known only once seen alive (a member destroyed before the first observation comes back healthy)'; From = 'if (kv.Value.Seen && !_byType.ContainsKey(kv.Key))'; To = 'if (kv.Value.Count > 0 && !_byType.ContainsKey(kv.Key))' },
  @{ Id = 'M43'; File = 'BossFleeRules.cs'; What = 'R5: freeze observation during grace again'; From = '_pending = tick < _thawAt;'; To = 'if (tick < _thawAt) return false; _pending = false;' },
  @{ Id = 'M44'; File = 'BossFleeRules.cs'; What = 'R5: vanished cores are counted as dead during partial flight'; From = 'bool vanished = core && !active && !killed;'; To = 'bool vanished = false;' },
  @{ Id = 'M42'; File = 'BossFleeRules.cs'; What = 'R4-1: the relocation judges only the core box again (round-3 behaviour, at the call the host makes)'; From = '(x, y) => FamilyFree(family, x - coreX, y - coreY, boxFree)'; To = '(x, y) => boxFree(family[0].Moved(x - coreX, y - coreY))' }
)
$lines = @()
foreach ($m in $mutants) {
  $dir = Join-Path $out ($m.Id + '-src')
  if (-not ([IO.Path]::GetFullPath($dir).StartsWith([IO.Path]::GetFullPath($out) + [IO.Path]::DirectorySeparatorChar))) { throw 'mutant output outside intended directory' }
  if (Test-Path $dir) { Remove-Item -Recurse -Force $dir }
  Copy-Item $src $dir -Recurse
  $env:BOSSRUSH_BUILDTXT = $null
  $props = @("-p:BossRushDir=$($dir -replace '\\', '/')")
  if ($m.File -eq 'build.txt') { Copy-Item $buildTxt (Join-Path $dir 'build.txt'); $env:BOSSRUSH_BUILDTXT = Join-Path $dir 'build.txt' }
  elseif ($m.File -eq 'TerrasmashModes.cs') { Copy-Item (Join-Path $terrasmash $m.File) (Join-Path $dir $m.File); $props += "-p:StaminaFile=$((Join-Path $dir $m.File) -replace '\\', '/')" }
  elseif ($m.File -eq 'FloorCellReader.cs') { Copy-Item (Join-Path $terrasmash $m.File) (Join-Path $dir $m.File); $props += "-p:ReaderFile=$((Join-Path $dir $m.File) -replace '\\', '/')" }
  $f = Join-Path $dir $m.File
  $text = [IO.File]::ReadAllText($f).Replace("`r`n", "`n")
  $m.From = $m.From.Replace("`r`n", "`n")
  $m.To = $m.To.Replace("`r`n", "`n")
  if (-not $text.Contains($m.From)) { throw "$($m.Id): the text to mutate is not in $($m.File): $($m.From)" }
  [IO.File]::WriteAllText($f, $text.Replace($m.From, $m.To))
  $log = Join-Path $out ($m.Id + '.log')
  Push-Location $here
  $ErrorActionPreference = 'Continue'   # a mutant may crash the suite (stderr): that is a catch too, never a script stop
  try { & dotnet run -c Release --no-restore @props *> $log; $code = $LASTEXITCODE } finally { Pop-Location; $ErrorActionPreference = 'Stop' }
  $failed = @(Select-String -Path $log -Pattern '^FAIL' | ForEach-Object { $_.Line })
  $result = Select-String -Path $log -Pattern 'TEST RESULT' | Select-Object -First 1 | ForEach-Object { $_.Line }
  $caught = ($code -ne 0)
  $line = "{0} {1}: {2} -> exit {3}, {4}; {5} check(s) failed{6}" -f $m.Id, $(if ($caught) { 'CAUGHT' } else { 'MISSED' }), $m.What, $code, $result, $failed.Count, $(if ($failed.Count -gt 0) { '; first: ' + $failed[0] } else { '' })
  Write-Host $line
  $lines += $line
  Remove-Item -Recurse -Force $dir
  $env:BOSSRUSH_BUILDTXT = $null
}
$lines | Set-Content (Join-Path $out 'results.txt') -Encoding utf8
# the worktree compiles clean again (no mutant leaks: the copies are gone and the project points back at the worktree)
Push-Location $here
try { & dotnet run -c Release --no-restore *> (Join-Path $out 'clean.log'); $clean = $LASTEXITCODE } finally { Pop-Location }
"clean run after the mutants: exit $clean" | Add-Content (Join-Path $out 'results.txt') -Encoding utf8
Write-Host "clean run after the mutants: exit $clean"
