"""Verify ext.format.rar's public native ABI with independently decoded fixtures."""
import ctypes
import hashlib
import json
from pathlib import Path
import subprocess
import sys
import tempfile

plugin = ctypes.CDLL(str(Path(sys.argv[1]).resolve()))
fixtures = Path(sys.argv[2]).resolve()
byte_pointer = ctypes.c_void_p
request_types = [byte_pointer, ctypes.c_int, byte_pointer, byte_pointer,
                 ctypes.POINTER(byte_pointer), ctypes.POINTER(ctypes.c_int)]
plugin.mnx_plugin_request.argtypes = request_types
plugin.mnx_plugin_read_entry.argtypes = request_types[:4] + [byte_pointer, ctypes.c_int] + request_types[4:]
plugin.mnx_plugin_release.argtypes = [byte_pointer]
plugin.mnx_plugin_release.restype = None
plugin.mnx_plugin_abi_version.restype = ctypes.c_uint

def request(operation, *, preview=None, cancelled=False, **fields):
    value = {'operation': operation, 'hostVersion': '3.0.0',
             'minPluginVersion': '1.0.0', 'maxPluginVersion': '2.0.999', **fields}
    data = json.dumps(value).encode()
    result = byte_pointer()
    length = ctypes.c_int()
    callback = ctypes.CFUNCTYPE(ctypes.c_int, byte_pointer)(lambda _: int(cancelled))
    arguments = [data, len(data), callback, None]
    if preview is None:
        code = plugin.mnx_plugin_request(*arguments, ctypes.byref(result), ctypes.byref(length))
    else:
        code = plugin.mnx_plugin_read_entry(*arguments, preview, len(preview),
                                           ctypes.byref(result), ctypes.byref(length))
    try:
        assert code == 0 and result.value and length.value > 0, (operation, code)
        return json.loads(ctypes.string_at(result, length.value))
    finally:
        if result.value:
            plugin.mnx_plugin_release(result)

def verify(name, directory):
    archive = fixtures / name
    expected = directory / 'reference'
    subprocess.run(['unar', '-q', '-f', '-D', '-o', str(expected), str(archive)], check=True,
                   stdout=subprocess.DEVNULL, stderr=subprocess.PIPE)
    expected_files = {x.relative_to(expected).as_posix(): x for x in expected.rglob('*') if x.is_file()}
    listed = request('open', archivePath=str(archive))
    assert not listed.get('error'), listed
    actual = {item['path']: item['size'] for item in listed['entries']}
    assert actual == {path: item.stat().st_size for path, item in expected_files.items()}, (actual, expected_files)
    outputs = [{'entryPath': path, 'destination': str(directory/'output'/path)} for path in actual]
    reply = request('extract', archivePath=str(archive), outputs=outputs)
    assert not reply.get('error'), reply
    for path, expected_path in expected_files.items():
        expected_hash = hashlib.sha256(expected_path.read_bytes()).digest()
        assert hashlib.sha256((directory/'output'/path).read_bytes()).digest() == expected_hash, path

    entry, expected_path = next(iter(expected_files.items()))
    prefix = expected_path.read_bytes()[:64]
    buffer = (ctypes.c_char * len(prefix))()
    reply = request('read', archivePath=str(archive), entryPath=entry, entrySize=actual[entry], preview=buffer)
    assert reply.get('bytesRead') == len(prefix) and bytes(buffer) == prefix, reply
    assert request('extract', archivePath=str(archive), outputs=outputs).get('error'), 'overwrite was not checked'
    assert request('open', archivePath=str(archive), cancelled=True).get('cancelled')
    assert request('extract', archivePath=str(archive),
                   outputs=[{'entryPath':'../escape', 'destination':str(directory/'escape')}]).get('error')
    assert not (directory/'escape').exists()
    print('PASS', name, len(actual), 'files')

assert plugin.mnx_plugin_abi_version() == 1
descriptor = request('describe')['format']
assert descriptor['id'] == 'rarlab.rar'
assert descriptor['version'] == '2.0.0'
assert descriptor['minHostVersion'] == '2.0.0' and descriptor['maxHostVersion'] == '3.0.999'
assert '526172211A0700' in [x['magicHex'] for x in descriptor['versions']]
assert all(x['actions'] == 33 for x in descriptor['versions']), descriptor
assert request('negotiate', hostVersion='1.0.0').get('error')
assert request('negotiate', minPluginVersion='2.1.0').get('error')
with tempfile.TemporaryDirectory(prefix='mnx-rar-abi-') as scratch:
    work = Path(scratch)
    for number, name in enumerate(('Rar15.rar', 'Rar2.rar', 'Rar4.rar', 'Rar.solid.rar',
                                   'Rar2.multi.rar', 'Rar4.multi.part01.rar', 'Rar.multi.solid.part01.rar', 'Rar5.rar')):
        verify(name, work/str(number))
