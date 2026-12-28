"""Optional offline verification: python -m pip install pefile; python tests/verify_game.py PATH_TO_GAME_DIR"""
import hashlib
from pathlib import Path
import struct
import sys

import pefile

folder = Path(sys.argv[1])
path = folder / 'dirttown.exe'
raw = path.read_bytes()
expected = 'e657244cd510d797dbb0f9dce853051fdbb509ecb1f228be1060a4d8a7b14dcc'
assert hashlib.sha256(raw).hexdigest() == expected, 'Different build'
pe = pefile.PE(data=raw, fast_load=True)
pe.parse_data_directories(directories=[1])
assert pe.FILE_HEADER.TimeDateStamp == 0x6B306143
assert pe.OPTIONAL_HEADER.SizeOfImage == 0x20B0000
render_sig = bytes.fromhex('4157415641554154555756534881ecb80000000f11b424a0000000488b1df646')
assert pe.get_data(0x17515B0, 32) == render_sig
assert raw.count(render_sig) == 1
assert pe.get_data(0x92560A, 13).hex() == 'e8a1bfe200488bac2450170000'
assert pe.get_data(0x9192CB, 16).hex() == '488d8424afb70100488b8c2448f60300'
assert pe.get_data(0x92C063, 16).hex() == '488b8c2490180000c5fa119424b00600'
for caller in (0x92560F, 0x905A26, 0x96826A, 0x984EC5):
    assert pe.get_data(caller - 5, 1) == b'\xe8'
    disp = struct.unpack('<i', pe.get_data(caller - 4, 4))[0]
    assert caller + disp == 0x17515B0
ib = pe.OPTIONAL_HEADER.ImageBase
for vt, expected_fn in ((0x1D1CB60, 0x1A1CFE0), (0x1D1E650, 0x1A38590), (0x1D1FE00, 0x1A38590)):
    assert pe.get_qword_at_rva(vt + 0x38) - ib == expected_fn
steam = pefile.PE(str(folder / 'steam_api64.dll'), fast_load=True)
steam.parse_data_directories(directories=[0])
exports = {e.name: e.address for e in steam.DIRECTORY_ENTRY_EXPORT.symbols}
imports = next(row for row in pe.DIRECTORY_ENTRY_IMPORT if row.dll.lower() == b'steam_api64.dll')
for i, method in enumerate(['CreateListenSocketP2P', 'ConnectP2P', 'AcceptConnection', 'CloseConnection', 'CloseListenSocket']):
    name = b'SteamAPI_ISteamNetworkingSockets_' + method.encode()
    thunk = pe.get_qword_at_rva(0x206F7F0 + 8*i)
    assert pe.get_string_at_rva(thunk + 2) == name
    assert [row.address - ib for row in imports.imports if row.name == name] == [0x2070EA8 + 8*i]
    print(method, 'OK; names sharing export address:', list(exports.values()).count(exports[name]))
assert b'SteamAPI_SteamNetworkingMessages_SteamAPI_v002' in exports
print('PASS: staging5 build, render site, vtables and five separate game imports. No game execution.')
