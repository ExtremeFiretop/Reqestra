import importlib.util
import json
import struct
import tempfile
import zipfile
import tarfile
import io
import contextlib
import unittest
from pathlib import Path

spec=importlib.util.spec_from_file_location('runtime_security',Path(__file__).resolve().parents[1]/'verify-runtime-security.py')
m=importlib.util.module_from_spec(spec); spec.loader.exec_module(m)


def string(s):
    raw=s.encode(); n=len(raw); result=bytearray()
    while n>=128:
        result.append((n&127)|128); n>>=7
    result.append(n); return bytes(result)+raw


def fixture(app='Ombi', rid='win-x64', runtime='10.0.16', deps_version=None, marker_at=64, config_change=None, deps_change=None, major=6):
    names=['Microsoft.NETCore.App']+(['Microsoft.AspNetCore.App'] if app=='Ombi' else [])
    config={'runtimeOptions':{'tfm':'net10.0','includedFrameworks':[{'name':name,'version':runtime} for name in names]}}
    target='.NETCoreApp,Version=v10.0/'+rid
    packs={f'runtimepack.{name}.Runtime.{rid}/{deps_version or runtime}':{} for name in names}
    deps={'runtimeTarget':{'name':target},'libraries':packs.copy(),'targets':{target:packs.copy()}}
    if config_change: config_change(config)
    if deps_change: deps_change(deps)
    data=bytearray(marker_at+len(m.MARKER)+32); data[marker_at:marker_at+len(m.MARKER)]=m.MARKER
    entries=[]
    for suffix, kind, obj in [('.deps.json',3,deps),('.runtimeconfig.json',4,config)]:
        raw=json.dumps(obj).encode(); off=len(data); data.extend(raw); entries.append((off,len(raw),kind,app+suffix))
    header=len(data); struct.pack_into('<q',data,marker_at-8,header)
    data.extend(struct.pack('<IIi',major,0,len(entries))+string('test-id'))
    data.extend(struct.pack('<qqqqQ',entries[0][0],entries[0][1],entries[1][0],entries[1][1],0))
    for off,size,kind,name in entries: data.extend(struct.pack('<qqqB',off,size,0,kind)+string(name))
    return bytes(data)


class RuntimeSecurityTests(unittest.TestCase):
    def valid(self, data, app='Ombi',rid='win-x64'): return m.verify(data,app,rid,'10.0.16')
    def test_app(self): self.assertEqual(self.valid(fixture())['Microsoft.AspNetCore.App'],'10.0.16')
    def test_updater(self): self.assertEqual(len(self.valid(fixture('Ombi.Updater'),'Ombi.Updater')),1)
    def test_marker_beyond_4m(self): self.valid(fixture(marker_at=8_362_360))
    def test_all_rids(self):
        for rid in m.RIDS:
            with self.subTest(rid=rid): self.valid(fixture(rid=rid),rid=rid)
    def test_newer_patch(self): self.valid(fixture(runtime='10.0.17'))
    def test_old(self):
        with self.assertRaises(ValueError): self.valid(fixture(runtime='10.0.15'))
    def test_mismatch(self):
        with self.assertRaises(ValueError): self.valid(fixture(deps_version='10.0.15'))
    def test_wrong_rid(self):
        with self.assertRaises(ValueError): self.valid(fixture(),rid='linux-x64')
    def test_framework_dependent(self):
        with self.assertRaises(ValueError): self.valid(fixture(config_change=lambda c:c['runtimeOptions'].update({'framework':{'name':'Microsoft.NETCore.App'}})))
    def test_missing_aspnet(self):
        with self.assertRaises(ValueError): self.valid(fixture(config_change=lambda c:c['runtimeOptions']['includedFrameworks'].pop()))
    def test_truncated(self):
        with self.assertRaises(ValueError): self.valid(fixture()[:-10])
    def test_zero_offset(self):
        data=bytearray(fixture()); struct.pack_into('<q',data,56,0)
        with self.assertRaises(ValueError): self.valid(data)
    def test_unknown_version(self):
        with self.assertRaises(ValueError): self.valid(fixture(major=7))
    def test_missing_marker(self):
        with self.assertRaises(ValueError): self.valid(b'not a bundle')
    def test_missing_target_pack(self):
        def change(d): d['targets'][d['runtimeTarget']['name']].clear()
        with self.assertRaises(ValueError): self.valid(fixture(deps_change=change))
    def test_zip_release(self):
        with tempfile.TemporaryDirectory() as d:
            path=Path(d)/'win-x64.zip'
            with zipfile.ZipFile(path,'w') as z:
                z.writestr('Ombi.exe',fixture()); z.writestr('updater/Ombi.Updater.exe',fixture('Ombi.Updater'))
            with contextlib.redirect_stdout(io.StringIO()): m.inspect_archive(path,'win-x64','10.0.16')
    def test_tar_release(self):
        with tempfile.TemporaryDirectory() as d:
            path=Path(d)/'linux-x64.tar.gz'
            with tarfile.open(path,'w:gz') as t:
                for name, app in [('./Ombi','Ombi'),('./updater/Ombi.Updater','Ombi.Updater')]:
                    data=fixture(app,rid='linux-x64'); entry=tarfile.TarInfo(name); entry.size=len(data); t.addfile(entry,io.BytesIO(data))
            with contextlib.redirect_stdout(io.StringIO()): m.inspect_archive(path,'linux-x64','10.0.16')
    def test_stale_updater_in_archive(self):
        with tempfile.TemporaryDirectory() as d:
            path=Path(d)/'win-x64.zip'
            with zipfile.ZipFile(path,'w') as z:
                z.writestr('Ombi.exe',fixture()); z.writestr('updater/Ombi.Updater.exe',fixture('Ombi.Updater',runtime='10.0.15'))
            with contextlib.redirect_stdout(io.StringIO()), self.assertRaises(ValueError): m.inspect_archive(path,'win-x64','10.0.16')
    def test_absent_updater_in_archive(self):
        with tempfile.TemporaryDirectory() as d:
            path=Path(d)/'win-x64.zip'
            with zipfile.ZipFile(path,'w') as z: z.writestr('Ombi.exe',fixture())
            with contextlib.redirect_stdout(io.StringIO()), self.assertRaises(ValueError): m.inspect_archive(path,'win-x64','10.0.16')
    def test_incomplete_release(self):
        with tempfile.TemporaryDirectory() as d, self.assertRaises(ValueError): m.inspect_release(Path(d),'10.0.16')
    def test_security_feed(self):
        self.assertEqual(m.latest_security({'channel-version':'10.0','releases':[{'security':True,'release-version':'10.0.16'},{'security':False,'release-version':'10.0.17'},{'security':True,'release-version':'10.0.9'}]}),'10.0.16')
    def test_security_feed_ignores_recognized_prereleases(self):
        feed = {'channel-version': '10.0', 'releases': [
            {'security': True, 'release-version': '10.0.0-rc.2'},
            {'security': True, 'release-version': '10.0.0-preview.7.12345.1'},
            {'security': True, 'release-version': '10.0.17-rc.1'},
            {'security': True, 'release-version': '10.0.16'},
            {'security': True, 'release-version': '10.0.9'},
        ]}
        self.assertEqual(m.latest_security(feed), '10.0.16')

    def test_security_feed_only_prereleases_fails_closed(self):
        with self.assertRaises(ValueError):
            m.latest_security({'channel-version': '10.0', 'releases': [
                {'security': True, 'release-version': '10.0.0-rc.2'}]})

    def test_security_feed_malformed_security_version_fails_closed(self):
        for invalid in ('10.0.16-bogus', '10.0.0-rc', '9.0.16', None):
            with self.subTest(invalid=invalid), self.assertRaises(ValueError):
                m.latest_security({'channel-version': '10.0', 'releases': [
                    {'security': True, 'release-version': '10.0.16'},
                    {'security': True, 'release-version': invalid}]})

    def test_stable_version_parser_still_rejects_prerelease(self):
        with self.assertRaises(ValueError):
            m.version('10.0.16-rc.2')

    def test_prerelease_bundle_still_rejected(self):
        with self.assertRaises(ValueError):
            self.valid(fixture(runtime='10.0.16-rc.2'))

    def test_no_security_feed(self):
        with self.assertRaises(ValueError): m.latest_security({'channel-version':'10.0','releases':[]})

if __name__=='__main__': unittest.main()
