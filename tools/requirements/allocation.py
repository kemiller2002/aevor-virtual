#!/usr/bin/env python3
"""The allocation of every AV requirement to one implementation package.

Single source for requirements/av-catalog.json (generate-catalog.py) and the
Praxis work items created for EQ-085..EQ-090 (WI-0001). Changing an allocation
means updating the owning work items' descriptions as well; the foundation
traceability test fails until both agree.
"""

def ids(*spec):
    out = []
    for s in spec:
        if isinstance(s, tuple):
            out += list(range(s[0], s[1] + 1))
        else:
            out.append(s)
    return [f"AV-{n:03d}" for n in out]

PACKAGES = {
    "EQ-085": {
        "package": "A",
        "title": "Rules engine and rules packages",
        "requirements": ids(8, 9, 10, 12, 13, 14, 16, 17, 23, 24, 75, 137, 147, 148, 159),
    },
    "EQ-086": {
        "package": "A",
        "title": "Table gameplay domain: rooms, dice, decks, draws, characters, encounters, reactions, handouts",
        "requirements": ids(1, 6, 11, 15, (18, 22), (25, 42), 50, (107, 118), (131, 136), (142, 146)),
    },
    "EQ-087": {
        "package": "B",
        "title": "Persistence, synchronization, offline storage and access control",
        "requirements": ids((2, 5), 7, 43, (45, 49), 51, (60, 65), 76, (79, 81), (119, 130), 149, 150, 157, 158, 160),
    },
    "EQ-088": {
        "package": "C",
        "title": "User interface, accessibility and the Aevor theme",
        "requirements": ids((52, 59), (83, 106), 139, 154, 155, 156),
    },
    "EQ-089": {
        "package": "D",
        "title": "Playtest evidence, practice and research",
        "requirements": ids((66, 73), 138, 140, 141, 151),
    },
    "EQ-090": {
        "package": "E",
        "title": "Integration, quality, operations and Echelon conformance",
        "requirements": ids(44, 74, 77, 78, 82, 152, 153, (161, 165)),
    },
}
