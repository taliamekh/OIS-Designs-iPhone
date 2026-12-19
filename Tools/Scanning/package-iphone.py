"""Repackage the unsigned Unity export for development signing on Windows."""
from pathlib import Path
from zipfile import ZipFile
import plistlib
import struct
import sys


def require(condition, message):
    if not condition:
        raise ValueError(message)


def check_stub(data):
    # Xcode may leave a universal placeholder behind for a static framework.
    if data.startswith(b'\xca\xfe\xba\xbe'):
        count, cpu, _, offset, size = struct.unpack_from('>5I', data, 4)
        require(count == 1 and cpu == 0x100000c, 'Unexpected UnityRuntime slices')
        data = data[offset:offset + size]
    magic, cpu, _, kind, commands = struct.unpack_from('<5I', data)
    require((magic, cpu, kind) == (0xfeedfacf, 0x100000c, 6), 'Unexpected UnityRuntime image')
    sections = []
    pos = 32
    for _ in range(commands):
        command, length = struct.unpack_from('<II', data, pos)
        require(length >= 8 and pos + length <= len(data), 'Malformed load command')
        if command == 0x19:  # LC_SEGMENT_64
            for i in range(struct.unpack_from('<I', data, pos + 64)[0]):
                section = pos + 72 + 80 * i
                name, size = struct.unpack_from('<16s24xQ', data, section)
                sections.append((name.rstrip(b'\0'), size))
        pos += length
    require(sections == [(b'__text', 0)], 'UnityRuntime is not an empty stub')


def package(source, output):
    with ZipFile(source) as ipa:
        names = ipa.namelist()
        require(len(names) == len(set(names)), 'Duplicate archive entries')
        app, = [p[:-10] for p in names if p.startswith('Payload/') and
                p.endswith('.app/Info.plist') and p.count('/') == 2]
        runtime = app + 'Frameworks/UnityRuntime.framework/'
        manifest = runtime + 'PrivacyInfo.xcprivacy'
        info = plistlib.loads(ipa.read(app + 'Info.plist'))
        require(info['CFBundleIdentifier'] == 'com.oisdesigns.roompreview', 'Unexpected app')
        require(app + 'PrivacyInfo.xcprivacy' not in names, 'Merge app privacy manifests first')
        require('NSPrivacyAccessedAPITypes' in plistlib.loads(ipa.read(manifest)), 'Missing runtime declarations')
        for name in names:
            if name.startswith(runtime):
                part = name[len(runtime):]
                require(part in ('', 'Info.plist', 'PrivacyInfo.xcprivacy', 'UnityRuntime')
                        or part.startswith('_CodeSignature/'), 'Unexpected runtime resource: ' + name)
            else:
                require('/_CodeSignature/' not in name and not name.endswith('.mobileprovision'),
                        'Expected unsigned build input')
        if runtime + 'UnityRuntime' in names:
            check_stub(ipa.read(runtime + 'UnityRuntime'))
        for name in [info['CFBundleExecutable'], 'Frameworks/UnityFramework.framework/UnityFramework',
                     'Frameworks/OISRoomScanner.framework/OISRoomScanner']:
            require(b'UnityRuntime.framework' not in ipa.read(app + name), 'Runtime dependency in ' + name)
        with ZipFile(output, 'x') as result:
            for entry in ipa.infolist():
                if entry.filename.startswith(runtime) and entry.filename != manifest:
                    continue
                data = ipa.read(entry)
                if entry.filename == manifest:
                    entry.filename = app + 'PrivacyInfo.xcprivacy'
                result.writestr(entry, data)
    with ZipFile(output) as result:
        require(not any(n.startswith(runtime) for n in result.namelist()), 'Runtime stub left in IPA')
        require(result.testzip() is None, 'Damaged output IPA')


if __name__ == '__main__':
    package(Path(sys.argv[1]), Path(sys.argv[2]))
