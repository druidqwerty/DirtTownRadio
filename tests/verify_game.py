"""Optional offline verification: python -m pip install pefile; python tests/verify_game.py PATH_TO_GAME_DIR"""
import hashlib
from pathlib import Path
import sys

import pefile

folder = Path(sys.argv[1])
path = folder / 'dirttown.exe'
expected = 'd89a27086e3216095316de691b247a2f03c538ccd04f6ec7aaa48a646bdb8876'
assert hashlib.sha256(path.read_bytes()).hexdigest() == expected, 'Different build'
pe = pefile.PE(str(path), fast_load=True)
pe.parse_data_directories(directories=[1])
assert pe.FILE_HEADER.TimeDateStamp == 0x6B2C327F
assert pe.OPTIONAL_HEADER.SizeOfImage == 0x224F000
assert pe.get_data(0x95BB86, 5).hex() == 'e8e501ed00'
assert pe.get_data(0x182BD70, 12).hex() == '415741564155415455575653'
steam = pefile.PE(str(folder / 'steam_api64.dll'), fast_load=True)
steam.parse_data_directories(directories=[0])
exports = {e.name: e.address for e in steam.DIRECTORY_ENTRY_EXPORT.symbols}
imports = next(row for row in pe.DIRECTORY_ENTRY_IMPORT if row.dll.lower() == b'steam_api64.dll')
for i, method in enumerate(['CreateListenSocketP2P', 'ConnectP2P', 'AcceptConnection', 'CloseConnection', 'CloseListenSocket']):
    name = b'SteamAPI_ISteamNetworkingSockets_' + method.encode()
    thunk = pe.get_qword_at_rva(0x220E7D0 + 8*i)
    assert pe.get_string_at_rva(thunk + 2) == name
    assert [row.address - pe.OPTIONAL_HEADER.ImageBase for row in imports.imports if row.name == name] == [0x220FE68 + 8*i]
    print(method, 'OK; names sharing export address:', list(exports.values()).count(exports[name]))
assert b'SteamAPI_SteamNetworkingMessages_SteamAPI_v002' in exports
print('PASS: build, render site and five separate game imports. No game execution.')
