#!/usr/bin/env python3
"""Collect unchanged notices from the runtime packs selected by restore."""
import argparse
import json
import re
import shutil
from pathlib import Path


def collect(assets_path: Path, destination: Path, runtime: str) -> int:
    assets = json.loads(assets_path.read_text())
    folders = [Path(folder) for folder in assets['packageFolders']]
    packs = set()
    for framework in assets['project']['frameworks'].values():
        for dependency in framework.get('downloadDependencies', []):
            name = dependency['name'].lower()
            if not name.startswith(('microsoft.netcore.app.runtime.', 'microsoft.aspnetcore.app.runtime.')):
                continue
            if not name.endswith('.' + runtime):
                continue
            bounds = dependency['version'].strip('[]').split(',')
            version = bounds[0].strip()
            if not re.fullmatch(r'[0-9A-Za-z.-]+', version) or any(bound.strip() != version for bound in bounds):
                raise ValueError(f'Runtime pack version is not pinned: {name}')
            packs.add((name, version))
    if not any(name.startswith('microsoft.netcore.app.runtime.') for name, _ in packs):
        raise ValueError(f'No restored runtime pack found for {runtime}')

    count = 0
    for name, version in sorted(packs):
        package = next((folder / name / version for folder in folders if (folder / name / version).is_dir()), None)
        if package is None:
            raise FileNotFoundError(f'Restored runtime pack is missing: {name}/{version}')
        notices = [path for path in package.iterdir() if path.is_file() and
                   ('license' in path.name.lower() or 'notice' in path.name.lower()) and
                   path.suffix.lower() in {'.txt', '.md', ''}]
        if not notices:
            raise FileNotFoundError(f'No runtime notices found: {name}/{version}')
        target = destination / f'{name}-{version}'
        target.mkdir(parents=True, exist_ok=True)
        for notice in notices:
            shutil.copy2(notice, target / notice.name)
            count += 1
    return count


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('assets', type=Path)
    parser.add_argument('destination', type=Path)
    parser.add_argument('runtime')
    arguments = parser.parse_args()
    print(f'Collected {collect(arguments.assets, arguments.destination, arguments.runtime)} runtime notice files.')
