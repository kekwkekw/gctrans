"""GCCanvas EditionFormat, TranslationCache and Android StarterSeed byte budgets."""
import io
import zipfile

MIB = 1024 * 1024
MAX_FILE = 32 * MIB
MAX_INVENTORY = 8 * MIB
MAX_EDITION_BYTES = 4096
MAX_SEED = 32 * MIB
COMPRESS_LEVEL = 9
ZIP_TIME = (2026, 1, 1, 0, 0, 0)


def require_size(name, size, limit):
    if type(size) is not int or not 0 < size <= limit:
        raise ValueError(f'EDITION_BYTE_LIMIT {name} bytes={size} max={limit}')


def check_file(name, size):
    limit = MAX_FILE
    if name.startswith('image-indexes/'):
        limit = 2 * MIB
    elif name.startswith('images/'):
        limit = 8 * MIB
    require_size(name, size, limit)


def check_seed_sizes(sizes):
    if len(sizes) != 6:
        raise ValueError('Expected six Android starter entries')
    if not {'ko/edition.json', 'ko/inventory.json', 'ko/master.json', 'ko/ui.json', 'ko/names.json'} <= sizes.keys():
        raise ValueError('Missing Android starter core entry')
    for name, size in sizes.items():
        require_size(name, size, MAX_FILE)
    require_size('ko/edition.json', sizes['ko/edition.json'], MAX_EDITION_BYTES)
    require_size('ko/inventory.json', sizes['ko/inventory.json'], MAX_INVENTORY)
    require_size('Android starter uncompressed', sum(sizes.values()), MAX_SEED)


def build_seed_zip(entries):
    check_seed_sizes({name: len(raw) for name, raw in entries.items()})
    buf = io.BytesIO()
    with zipfile.ZipFile(buf, 'w', compression=zipfile.ZIP_DEFLATED, compresslevel=COMPRESS_LEVEL) as zf:
        for path in sorted(entries):
            zi = zipfile.ZipInfo(path, ZIP_TIME)
            zi.create_system = 0
            zi.external_attr = 0o644 << 16
            zf.writestr(zi, entries[path], compress_type=zipfile.ZIP_DEFLATED, compresslevel=COMPRESS_LEVEL)
    raw = buf.getvalue()
    require_size('Android starter ZIP', len(raw), MAX_SEED)
    return raw


def check_edition(files, index, inventory, pointer):
    for name, raw in files.items():
        check_file(name, len(raw))
    core = {'ko/' + name: files[name] for name in ('names.json', 'ui.json', 'master.json', index)}
    core.update({'ko/edition.json': pointer, 'ko/inventory.json': inventory})
    build_seed_zip(core)
