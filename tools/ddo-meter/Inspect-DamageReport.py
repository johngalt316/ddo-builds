r"""Check the on-disk x64 DDO client for damage-report format strings and code references.
Usage: python Inspect-DamageReport.py path\to\dndclient64.exe
Read-only. Does not load or execute the client. Requires Python 3.10+.
"""
import hashlib
from pathlib import Path
import re
from struct import iter_unpack, unpack_from
import sys


def inspect(path):
    data = path.read_bytes()
    pe = unpack_from("<I", data, 60)[0]
    if data[pe:pe+4] != b"PE\0\0" or unpack_from("<H", data, pe+4)[0] != 0x8664:
        raise ValueError("Expected an x64 Windows executable")
    count = unpack_from("<H", data, pe+6)[0]
    table = pe + 24 + unpack_from("<H", data, pe+20)[0]
    sections = {}
    for n in range(count):
        name, size, rva, raw_size, offset = unpack_from("<8sIIII", data, table + n*40)
        sections[name.rstrip(b"\0")] = (rva, data[offset:offset+min(raw_size,size)])
    code_rva, code = sections[b".text"]
    string_rva, strings = sections[b".rdata"]
    _, pdata = sections[b".pdata"]
    functions = list(iter_unpack("<III", pdata[:len(pdata)//12*12]))
    labels = ["DamageReport contains", "Damage of type", "Represented damage types"]
    starts = {}
    for label in labels:
        for item in re.finditer(rb"(?:[\x20-\x7e]\x00){5,200}", strings):
            if label in item.group().decode("utf-16le"):
                starts[string_rva + item.start()] = label
    print(path.name, hashlib.sha256(data).hexdigest())
    found = set()
    # Candidate RIP-relative LEA references. Confirm boundaries with a disassembler.
    for ins in re.finditer(rb"[\x48-\x4f]\x8d[\x05\x0d\x15\x1d\x25\x2d\x35\x3d]", code):
        dest = code_rva + ins.end() + 4 + unpack_from("<i", code, ins.end())[0]
        if dest not in starts:
            continue
        site = code_rva + ins.start()
        parent = next((a for a,z,_ in functions if a <= site < z), None)
        print(starts[dest], "code RVA", hex(site), "function RVA", hex(parent) if parent else "unknown")
        found.add(starts[dest])
    if found != set(labels):
        print("Some anchors were absent. This check cannot establish that the report is missing.")
        return False
    return True


if __name__ == "__main__":
    sys.exit(0 if inspect(Path(sys.argv[1])) else 1)
