#!/usr/bin/env python3
"""Verify .NET 10 self-contained bundle metadata without executing the apphost.

Supports the .NET bundle v6 format. Unknown, malformed or ambiguous bundles fail.
This is a release-provenance check, not a binary signature or exploitability scan.
"""
import argparse
import hashlib
import json
import mmap
import re
import struct
import subprocess
import sys
import tarfile
import tempfile
import zipfile
import shutil
import stat
from pathlib import Path
from urllib.request import urlopen

MARKER = bytes.fromhex('8b1202b96a612038727b930214d7a03213f5b9e6efae3318ee3b2dce24b36aae')
POLICY = Path(__file__).with_name('dotnet-security-baseline.json')
FEED = 'https://builds.dotnet.microsoft.com/dotnet/release-metadata/10.0/releases.json'
RIDS = ('win-x64','win-x86','linux-x64','linux-arm','linux-arm64','osx-x64')
MAX_JSON = 32 * 1024 * 1024


def version(value):
    if not isinstance(value, str) or not re.fullmatch(r'10\.0\.\d+', value):
        raise ValueError(f'not a stable .NET 10 version: {value!r}')
    return tuple(map(int, value.split('.')))


def policy():
    p = json.loads(POLICY.read_text(encoding='utf-8'))
    version(p['runtime']); version(p['sdk'])
    return p


def latest_security(feed):
    if feed.get('channel-version') != '10.0':
        raise ValueError('unexpected Microsoft release channel')
    releases = feed['releases']
    versions = []
    for release in releases:
        if release.get('security') is not True:
            continue
        value = release['release-version']
        # The official channel includes historical security-marked previews/RCs.
        # They are not stable servicing releases. Only skip recognized prereleases
        # here; malformed entries and prerelease artifact versions still fail closed.
        if isinstance(value, str) and re.fullmatch(
                r'10\.0\.\d+-(?:preview|rc)\.\d+(?:\.[0-9A-Za-z-]+)*', value):
            continue
        versions.append(version(value))
    if not versions:
        raise ValueError('no security releases in official metadata')
    return '.'.join(map(str, max(versions)))


def upstream_check(p):
    with urlopen(FEED, timeout=30) as response:
        raw = response.read(16 * 1024 * 1024 + 1)
    if len(raw) > 16 * 1024 * 1024:
        raise ValueError('oversized release metadata')
    current = latest_security(json.loads(raw))
    if version(p['runtime']) < version(current):
        raise ValueError(f'approved runtime floor {p["runtime"]} is older than Microsoft security release {current}; update policy and rebuild')
    print(f'PASS: policy {p["runtime"]}; official security floor {current}')


class Reader:
    def __init__(self, data, offset):
        self.data, self.pos = data, offset
    def take(self, length):
        if length < 0 or self.pos < 0 or self.pos + length > len(self.data):
            raise ValueError('truncated bundle manifest')
        value = self.data[self.pos:self.pos+length]
        self.pos += length
        return value
    def unpack(self, fmt):
        return struct.unpack(fmt, self.take(struct.calcsize(fmt)))
    def string(self):
        length = 0
        for i in range(5):
            b = self.take(1)[0]
            length |= (b & 127) << (7*i)
            if not b & 128:
                if length > 4096:
                    raise ValueError('invalid bundle string length')
                return self.take(length).decode('utf-8', errors='strict')
        raise ValueError('invalid 7-bit string length')


def metadata(data, header, app):
    r = Reader(data, header)
    major, minor, count = r.unpack('<IIi')
    if (major, minor) != (6, 0) or not 1 <= count <= 50000:
        raise ValueError('unsupported bundle header or file count')
    if not r.string():
        raise ValueError('empty bundle ID')
    deps_offset, deps_size, config_offset, config_size, flags = r.unpack('<qqqqQ')
    expected = {app + '.deps.json': (deps_offset, deps_size, 3),
                app + '.runtimeconfig.json': (config_offset, config_size, 4)}
    found = {}
    for _ in range(count):
        off, size, compressed, kind = r.unpack('<qqqB')
        name = r.string()
        stored = compressed or size
        if off < 0 or size < 0 or compressed < 0 or off + stored > header:
            raise ValueError('bundle entry outside payload bounds')
        if name in expected:
            if name in found or compressed != 0 or (off,size,kind) != expected[name]:
                raise ValueError('manifest metadata mismatch or unsupported compressed JSON')
            if not 0 < size <= MAX_JSON:
                raise ValueError('invalid metadata size')
            found[name] = json.loads(data[off:off+size])
    if found.keys() != expected.keys():
        raise ValueError('required bundle metadata absent')
    return found[app+'.runtimeconfig.json'], found[app+'.deps.json']


def verify(data, app, rid, minimum):
    version(minimum)
    # Search entire file: markers beyond the first 4 MiB are normal for some hosts.
    valid = []
    start = 0
    while True:
        at = data.find(MARKER, start)
        if at < 0:
            break
        start = at + len(MARKER)
        if at < 8:
            continue
        header, = struct.unpack('<q', data[at-8:at])
        if header < at + len(MARKER) or header >= len(data):
            continue
        try:
            valid.append(metadata(data, header, app))
        except (ValueError, UnicodeError, struct.error):
            continue
    if len(valid) != 1:
        raise ValueError(f'expected one valid .NET v6 bundle; found {len(valid)}')
    config, deps = valid[0]
    opts = config['runtimeOptions']
    if opts.get('tfm') != 'net10.0' or 'framework' in opts or 'frameworks' in opts:
        raise ValueError('not a net10.0 self-contained configuration')
    frameworks = opts['includedFrameworks']
    names = ('Microsoft.NETCore.App', 'Microsoft.AspNetCore.App') if app == 'Ombi' else ('Microsoft.NETCore.App',)
    versions = {}
    target_name = deps['runtimeTarget']['name']
    if not target_name.endswith('/'+rid):
        raise ValueError(f'wrong runtime target: {target_name!r}')
    targets = deps['targets'][target_name]
    libraries = deps['libraries']
    for name in names:
        items = [f['version'] for f in frameworks if f['name'] == name]
        if len(items) != 1:
            raise ValueError(f'missing or duplicate included framework {name}')
        actual = items[0]
        if version(actual) < version(minimum):
            raise ValueError(f'{name} {actual} is below {minimum}')
        prefix = f'runtimepack.{name}.Runtime.{rid}/'
        keys = [k for k in libraries if k.startswith(prefix)]
        target_keys = [k for k in targets if k.startswith(prefix)]
        if keys != [prefix + actual] or target_keys != [prefix + actual]:
            raise ValueError(f'{name} runtime pack does not match configuration: {keys}, {target_keys}')
        versions[name] = actual
    return versions


def inspect(path, app, rid, minimum):
    with path.open('rb') as f, mmap.mmap(f.fileno(), 0, access=mmap.ACCESS_READ) as data:
        result = verify(data, app, rid, minimum)
        digest = hashlib.sha256(data).hexdigest()
    print(json.dumps({'file':str(path),'rid':rid,'sha256':digest,'frameworks':result}, sort_keys=True))


def inspect_archive(path, rid, minimum):
    ext = '.exe' if rid.startswith('win-') else ''
    expected = {'Ombi'+ext: 'Ombi', 'updater/Ombi.Updater'+ext: 'Ombi.Updater'}
    # Never extract archive paths; copy only the two expected ordinary files to
    # controlled temporary destinations. Fail on duplicate or non-regular entries.
    def check_members(entries, get_name, get_size, is_regular, open_member):
        for name, app in expected.items():
            matches = [entry for entry in entries if get_name(entry).removeprefix('./') == name]
            if len(matches) != 1 or not is_regular(matches[0]):
                raise ValueError(f'{path}: missing, duplicate or non-regular {name}')
            entry = matches[0]
            if not 0 < get_size(entry) <= 1024 * 1024 * 1024:
                raise ValueError(f'{path}: invalid executable size: {name}')
            with tempfile.TemporaryDirectory() as tmp:
                target = Path(tmp)/Path(name).name
                with open_member(entry) as source, target.open('wb') as output:
                    shutil.copyfileobj(source, output, 1024*1024)
                if target.stat().st_size != get_size(entry):
                    raise ValueError('archive member size mismatch')
                print(f'Checking archive {path}: {name}')
                inspect(target, app, rid, minimum)
    if path.name.endswith('.zip'):
        with zipfile.ZipFile(path) as z:
            check_members(z.infolist(), lambda e:e.filename, lambda e:e.file_size,
                          lambda e:not e.is_dir() and stat.S_IFMT(e.external_attr >> 16) in (0,stat.S_IFREG), z.open)
    elif path.name.endswith('.tar.gz'):
        with tarfile.open(path, 'r:gz') as t:
            check_members(t.getmembers(), lambda e:e.name, lambda e:e.size, lambda e:e.isfile(), t.extractfile)
    else:
        raise ValueError('unsupported archive format')


def inspect_release(directory, minimum):
    archives = [p for p in directory.rglob('*') if p.is_file() and p.name.endswith(('.zip','.tar.gz'))]
    expected = {rid + ('.zip' if rid.startswith('win-') else '.tar.gz'):rid for rid in RIDS}
    if sorted(p.name for p in archives) != sorted(expected):
        raise ValueError(f'expected exactly six release archives; found {[p.name for p in archives]}')
    for path in sorted(archives):
        inspect_archive(path,expected[path.name],minimum)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    sub = parser.add_subparsers(dest='cmd',required=True)
    sub.add_parser('floor'); sub.add_parser('sdk-floor'); sub.add_parser('check-upstream'); sub.add_parser('check-sdk')
    rel = sub.add_parser('release'); rel.add_argument('--artifacts', type=Path, required=True)
    arc = sub.add_parser('archive'); arc.add_argument('--rid', choices=RIDS, required=True); arc.add_argument('path', type=Path)
    b = sub.add_parser('bundle'); b.add_argument('--rid', choices=RIDS, required=True); b.add_argument('--directory', type=Path, required=True)
    one = sub.add_parser('file'); one.add_argument('--rid', choices=RIDS,required=True); one.add_argument('--app',choices=('Ombi','Ombi.Updater'),required=True); one.add_argument('path',type=Path)
    args = parser.parse_args()
    try:
        p = policy()
        if args.cmd == 'floor': print(p['runtime'])
        elif args.cmd == 'sdk-floor': print(p['sdk'])
        elif args.cmd == 'check-upstream': upstream_check(p)
        elif args.cmd == 'check-sdk':
            sdk = subprocess.check_output(['dotnet','--version'], text=True).strip()
            if version(sdk) < version(p['sdk']): raise ValueError(f'SDK {sdk} is below {p["sdk"]}')
            print(f'PASS: actual SDK {sdk}')
        elif args.cmd == 'archive': inspect_archive(args.path,args.rid,p['runtime'])
        elif args.cmd == 'release': inspect_release(args.artifacts,p['runtime'])
        elif args.cmd == 'file': inspect(args.path,args.app,args.rid,p['runtime'])
        else:
            ext = '.exe' if args.rid.startswith('win-') else ''
            inspect(args.directory/('Ombi'+ext),'Ombi',args.rid,p['runtime'])
            inspect(args.directory/'updater'/('Ombi.Updater'+ext),'Ombi.Updater',args.rid,p['runtime'])
        return 0
    except (OSError, ValueError, KeyError, TypeError, AttributeError, struct.error, subprocess.SubprocessError, zipfile.BadZipFile, tarfile.TarError) as e:
        print(f'FAIL: {e}',file=sys.stderr)
        return 1

if __name__ == '__main__':
    sys.exit(main())
