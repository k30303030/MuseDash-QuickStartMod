"""Read-only, bounded native disassembly using Cpp2IL method metadata."""
import argparse
import json
import struct
from pathlib import Path
import pefile
from capstone import Cs, CS_ARCH_X86, CS_MODE_64

p = argparse.ArgumentParser()
p.add_argument('game_assembly')
p.add_argument('method_map')
p.add_argument('pattern')
a = p.parse_args()
pe = pefile.PE(a.game_assembly)
base = pe.OPTIONAL_HEADER.ImageBase
raw_map = Path(a.method_map).read_bytes()
encoding = 'utf-16' if raw_map.startswith((b'\xff\xfe', b'\xfe\xff')) else 'utf-8-sig'
methods = json.loads(raw_map.decode(encoding))
names = {}
for m in methods:
    rva = int(m['attributes']['RVA'], 16)
    names.setdefault(base + rva, []).append(m['name'])
cs = Cs(CS_ARCH_X86, CS_MODE_64)
cs.detail = True
for m in methods:
    if a.pattern not in m['name']:
        continue
    rva = int(m['attributes']['RVA'], 16)
    length = int(m['attributes'].get('Length', '0'), 16)
    print('\n###', m['name'], hex(rva), hex(length))
    for i in cs.disasm(pe.get_data(rva, length), base + rva):
        comment = ''
        if i.mnemonic in ('call', 'jmp') and i.op_str.startswith('0x'):
            targets = names.get(int(i.op_str, 16), [])
            comment = ' | '.join(targets[:2]) + (f' (+{len(targets)-2} shared)' if len(targets) > 2 else '')
        for op in i.operands:
            if op.type == 3 and i.reg_name(op.mem.base) == 'rip':
                dest = i.address + i.size + op.mem.disp
                if i.mnemonic in ('movss', 'movsd'):
                    data = pe.get_data(dest-base, 8)
                    comment += f' float={struct.unpack("<f",data[:4])[0]} double={struct.unpack("<d",data)[0]}'
        print(f'{i.address-base:08x} {i.mnemonic:9} {i.op_str:50} {comment}')
