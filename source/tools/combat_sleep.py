# SPDX-License-Identifier: GPL-3.0-or-later
"""Decode the supported NPC sleep recipe from the player's archives.

This is deliberately a restricted decoder: an unfamiliar script/particle command
is an error, rather than a successful conversion with a silently disabled effect.
"""
import math
import struct


def scripts(data, animations):
    from gen_combat_data import archive
    arch = archive(data)
    roots = [v for k, v in arch['roots'].items() if k.startswith('ftData')]
    if len(roots) != 1:
        raise ValueError('expected one fighter data root')
    def word(at):
        if at < 32 or at + 4 > 32 + arch['data_size']:
            raise ValueError('script pointer outside archive data')
        return struct.unpack_from('>I', data, at)[0]
    table = 32 + word(32 + roots[0] + 12)
    actions = {}
    for at in range(table, 32 + arch['data_size'] - 23, 24):
        name_ptr, offset, size, script = struct.unpack_from('>4I', data, at)
        name_at = 32 + name_ptr
        if not 32 <= name_at < 32 + arch['data_size']:
            continue
        end = data.find(b'\0', name_at, 32 + arch['data_size'])
        name = data[name_at:end]
        for label in ('Start', 'Loop'):
            if name.endswith(('ACTION_FuraSleep' + label + '_figatree').encode()):
                actions[label] = (offset, size, 32 + script, name.decode())
    if set(actions) != {'Start', 'Loop'}:
        raise ValueError('sleep actions not found')
    def replay(pc):
        tick, events, calls, loops = 0, [], [], []
        animation_wait = False
        for _ in range(10000):
            value = word(pc); op = (value >> 24) & 0xFC; arg = value & 0x03FFFFFF
            pc += 4
            if op == 0:
                return events, tick
            if op == 4:
                tick += arg
            elif op == 8:
                tick = max(tick, arg)
            elif op == 12:
                if arg <= 0 or arg > 100:
                    raise ValueError('invalid sleep loop count')
                loops.append([pc, arg])
            elif op == 16:
                loops[-1][1] -= 1
                if loops[-1][1]:
                    pc = loops[-1][0]
                else:
                    loops.pop()
            elif op == 20:
                calls.append(pc + 4); pc = 32 + word(pc)
            elif op == 24:
                pc = calls.pop()
            elif op == 28:
                if not animation_wait or calls or loops or 32 + word(pc) != actions['Loop'][2]:
                    raise ValueError('unsupported sleep script jump')
                return events, tick
            elif op == 40:
                gfx = word(pc) >> 16
                # Packed signed fixed-point offsets (eight fractional bits): Z,Y,X, then ranges.
                z, y, x, rz, ry, rx = struct.unpack_from('>6h', data, pc + 4)
                if z or rz or ry or rx:
                    raise ValueError('sleep recipe needs unsupported depth/random offsets')
                events.append((tick, gfx, x / 256, y / 256)); pc += 16
            elif op == 68:
                pc += 8
            elif op == 32:
                animation_wait = True  # wait for the animation to wrap before the jump
            elif op in (160, 172, 184, 208):
                pass  # animation reset, texture, rumble, colour, foot placement
            else:
                raise ValueError('unsupported sleep action opcode %02x' % op)
        raise ValueError('sleep script does not terminate')
    start, _ = replay(actions['Start'][2]); loop, period = replay(actions['Loop'][2])
    if len(start) < 2 or len(loop) < 2 or len({e[1] for e in start + loop}) != 1:
        raise ValueError('sleep scripts do not describe one regular particle')
    def duration(label):
        offset, size, _, name = actions[label]
        anim = animations[offset:offset + size]
        aa = archive(anim)
        frames = struct.unpack_from('>f', anim, 32 + aa['roots'][name] + 8)[0]
        if not math.isfinite(frames) or frames <= 0:
            raise ValueError('invalid sleep animation length')
        return math.ceil(frames)
    start_duration, loop_duration = duration('Start'), duration('Loop')
    if period > loop_duration:
        raise ValueError('sleep script extends past its looping animation')
    result = {}
    for label, events in [('start', start), ('loop', loop)]:
        step = events[1][0] - events[0][0]
        if step <= 0 or any(e != (events[0][0] + i * step, *events[0][1:]) for i, e in enumerate(events)):
            raise ValueError('irregular sleep emission schedule')
        result.update({label+'First': events[0][0], label+'Step': step,
                       label+'Count': len(events), label+'X': events[0][2], label+'Y': events[0][3]})
    # The first managed update is tick zero; the initial script timer is decremented before execution.
    result['startFirst'] = max(0, result['startFirst'] - 1)
    result['loopFirst'] += start_duration
    result['loopPeriod'] = loop_duration
    return result, start[0][1]


def decode(data, cmd, header, fighter, animations):
    recipe, _ = scripts(fighter, animations)
    if header['type'] != 2 or header['radius'] >= 0 or header['angle'] < 0:
        raise ValueError('unsupported sleep generator geometry')
    pc, tick = cmd + 0x3C, 0
    sizes, prims, envs = [], [], []
    pose, palette = None, 0xFF  # texture format sentinel: no palette selected
    prim_env = False
    def byte():
        nonlocal pc
        value = data[pc]; pc += 1
        return value
    def count():
        n = byte()
        return ((n & 127) << 8) + byte() if n & 128 else n
    for _ in range(1000):
        op = byte()
        if op < 128:
            wait = op & 31
            if op & 32:
                wait = (wait << 8) + byte()
            if op & 64:
                pose = byte()
            tick += wait
        elif op == 0xA0:
            duration = count(); value = struct.unpack_from('>f', data, pc)[0]; pc += 4
            if not math.isfinite(value):
                raise ValueError('non-finite particle size')
            sizes.append((tick, duration, value))
        elif op & 0xF0 in (0xC0, 0xD0):
            duration = count()
            # This recipe supports full RGBA setup and alpha-only fade.
            mask = op & 15
            if mask not in (15, 8):
                raise ValueError('unsupported sleep colour channel mask')
            values = [byte() for channel in range(4) if mask & (1 << channel)]
            (prims if op & 0xF0 == 0xC0 else envs).append((tick, duration, mask, values))
        elif op == 0xAD:
            prim_env = True
        elif op == 0xE3:
            palette = byte()
        elif op in (0xFE, 0xFF):
            break
        else:
            raise ValueError('unsupported sleep particle opcode %02x' % op)
    else:
        raise ValueError('particle command limit exceeded')
    if (header['life'] <= 0 or any(item[2] <= 0 for item in sizes)
            or len(sizes) != 2 or sizes[0][:2] != (0, 0) or sizes[1][:2] != (0, header['life'])):
        raise ValueError('unsupported size interpolation')
    if len(prims) != 4 or len(envs) != 2 or pose is None or palette is None or not prim_env:
        raise ValueError('incomplete sleep particle commands')
    initial, hold, colour_fade, fade = prims
    if (initial[:3] != (0, 0, 15) or hold[0] != 0 or hold[2:] != initial[2:]
            or colour_fade != (hold[1], fade[1], 15, initial[3][:3] + [0])
            or fade[1] <= 0 or fade[0] != hold[1] or fade[2:] != (8, [0])
            or fade[0] + fade[1] != header['life'] or tick != header['life']
            or envs[0][:3] != (0, 0, 15) or envs[1][2:] != envs[0][2:]):
        raise ValueError('unsupported sleep colour interpolation')
    def rgba(values):
        r,g,b,a = values
        return r | g << 8 | b << 16 | a << 24
    recipe.update(complete=True, life=header['life'], fadeTicks=fade[1],
        rise=header['vy'], spin=header['grav'], spreadStart=abs(header['radius']),
        spreadPerRise=math.tan(header['angle']), sizeStart=sizes[0][2], sizeEnd=sizes[1][2],
        texGroup=header['texGroup'], texPose=pose, texPalette=palette,
        kind=header['kind'] | (1 << 2) | (1 << 7) | (1 << 10),
        prim=rgba(initial[3]) & 0xFFFFFF, env=rgba(envs[0][3]),
        # Host-owned unlit white material and always-pass GX comparisons.
        mat=0xFFFFFFFF, alphaCompare=7 | (7 << 3))
    return recipe
