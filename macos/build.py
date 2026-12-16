import argparse
import os
from pathlib import Path
import plistlib
import shutil
import stat
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET
from zipfile import ZIP_DEFLATED, ZipFile, ZipInfo

from PIL import Image


def write_licenses(go, source, environment, destination):
    def go_path(*arguments):
        result = subprocess.check_output([go, *arguments], cwd=source, env=environment, text=True)
        return Path(result.strip())

    go_license = go_path('env', 'GOROOT') / 'LICENSE'
    purego = go_path('list', '-m', '-f', '{{.Dir}}', 'github.com/ebitengine/purego')
    sections = [('Go runtime', go_license), ('purego', purego / 'LICENSE')]
    if (purego / 'NOTICE').is_file():
        sections.append(('purego notice', purego / 'NOTICE'))
    with destination.open('w', encoding='utf-8', newline='\n') as licenses:
        licenses.write('\n\n'.join(f'{title}\n\n{path.read_text(encoding="utf-8")}' for title, path in sections))


def package(go, signer):
    root = Path(__file__).resolve().parent.parent
    source = root / 'macos'
    version = ET.parse(root / 'desktop' / 'Checklist.csproj').findtext('.//Version')
    output = root / 'release' / version
    output.mkdir(parents=True, exist_ok=True)
    scratch = root / '.build'
    scratch.mkdir(exist_ok=True)
    archive = output / f'Checklist-{version}-macOS-arm64.zip'

    with tempfile.TemporaryDirectory(prefix='checklist-macos-', dir=scratch) as temporary:
        temporary = Path(temporary)
        app = temporary / 'Checklist.app'
        contents = app / 'Contents'
        resources = contents / 'Resources'
        executable = contents / 'MacOS' / 'Checklist'
        resources.mkdir(parents=True)
        executable.parent.mkdir()

        environment = dict(os.environ, GOOS='darwin', GOARCH='arm64', CGO_ENABLED='0')
        subprocess.run([go, 'build', '-trimpath', '-ldflags=-s -w', '-o', str(executable), '.'],
                       cwd=source, env=environment, check=True)
        executable.chmod(0o755)
        plist = plistlib.loads((source / 'Info.plist').read_bytes())
        plist.update(CFBundleShortVersionString=version, CFBundleVersion=version)
        (contents / 'Info.plist').write_bytes(plistlib.dumps(plist))
        shutil.copyfile(root / 'index.html', resources / 'index.html')
        shutil.copyfile(root / 'project-workbook.js', resources / 'project-workbook.js')
        write_licenses(go, source, environment, resources / 'ThirdPartyLicenses.txt')
        with Image.open(root / 'desktop' / 'Checklist.ico') as icon:
            icon.save(resources / 'AppIcon.icns')

        if signer:
            subprocess.run([signer, 'sign', str(app)], check=True)
        else:
            subprocess.run(['codesign', '--force', '--sign', '-', str(app)], check=True)
            subprocess.run(['codesign', '--verify', '--strict', str(app)], check=True)

        staged = temporary / archive.name
        with ZipFile(staged, 'w', ZIP_DEFLATED) as zipped:
            for file in sorted(app.rglob('*')):
                if not file.is_file():
                    continue
                entry = ZipInfo.from_file(file, file.relative_to(temporary).as_posix())
                entry.create_system = 3
                entry.external_attr = (stat.S_IFREG | (0o755 if file == executable else 0o644)) << 16
                zipped.writestr(entry, file.read_bytes(), compress_type=ZIP_DEFLATED, compresslevel=9)
        with ZipFile(staged) as zipped:
            if zipped.testzip() is not None:
                raise RuntimeError('ZIP verification failed')
        staged.replace(archive)
    print(archive)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description='Build and package Checklist for Apple Silicon.')
    parser.add_argument('--go', default='go', help='Go executable')
    parser.add_argument('--signer', help='rcodesign executable when building off macOS')
    args = parser.parse_args()
    if not args.signer and sys.platform != 'darwin':
        parser.error('building off macOS requires --signer')
    package(args.go, args.signer)
