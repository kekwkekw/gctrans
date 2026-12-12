"""Resolve one coherent WebGL/R18 deployment before advancing crawler state."""
from dataclasses import asdict, dataclass
import hashlib
import json
import os
import re
import time
import uuid

from .source_http import ALLOWED_HOST, BOOTSTRAP_URL, fetch_file, fetch_json
from .source_scan import safe_key

CDN = "https://" + ALLOWED_HOST
DEFAULT_MANIFEST = CDN + "/files/manifest/webgl/r18/manifest.json"
DEFAULT_RESOURCE = "/secure/data/production/webgl/resources/"
CATALOGS = ("assetbundle", "master", "advvoice")


def _path(value, prefix, suffix):
    # Only the two observed public namespaces may be used. In particular, the
    # private signer never receives a path, host or query from an arbitrary URL.
    if not isinstance(value, str) or not value.startswith(CDN + prefix):
        raise ValueError("SOURCE_DEPLOYMENT_PATH")
    path = value[len(CDN):].removesuffix("/") if suffix == "/resources" else value[len(CDN):]
    if not path.endswith(suffix) or not re.fullmatch(r"/[A-Za-z0-9_./-]+", path):
        raise ValueError("SOURCE_DEPLOYMENT_PATH")
    safe_key(path[1:])
    return path


def _number(value):
    if type(value) not in (int, str) or not re.fullmatch(r"[0-9]{1,20}", str(value)):
        raise ValueError("SOURCE_DEPLOYMENT_VERSION")
    return str(value)


@dataclass(frozen=True)
class Deployment:
    manifest: str
    resource_path: str
    version: str
    notinit_version: str
    webgl_versions: dict

    def report(self):
        return {**asdict(self), "source": "WEBGL_R18_BOOTSTRAP",
                "manifest_path_changed": self.manifest != DEFAULT_MANIFEST,
                "resource_path_changed": self.resource_path != DEFAULT_RESOURCE}

    def catalog(self, name):
        if name not in CATALOGS:
            raise ValueError("SOURCE_CATALOG_NAME")
        return self.manifest.rsplit("/", 1)[0] + "/" + name + ".json"

    def params(self):
        return {"v": self.version + self.notinit_version, "_": str(time.time_ns())}


def resolve(client):
    boot = fetch_json(client, BOOTSTRAP_URL, params={"_": str(time.time_ns())})
    contents, versions = boot.get("contents"), boot.get("versions", {})
    if not isinstance(contents, dict) or not isinstance(versions, dict):
        raise ValueError("SOURCE_BOOTSTRAP_SCHEMA")
    manifest = CDN + _path(contents.get("path"), "/files/manifest/webgl/r18/", "/manifest.json")
    config = fetch_json(client, manifest, params={"t": _number(boot.get("timestamp")), "_": str(time.time_ns())})
    urls, resource = config.get("url"), config.get("resource")
    if not isinstance(urls, dict) or not isinstance(resource, dict):
        raise ValueError("SOURCE_DEPLOYMENT_SCHEMA")
    path = _path(urls.get("resource"), "/secure/data/production/webgl/", "/resources")
    fields = ("gc_asset_bundle_manifest_webgl_r18", "webgl_asset_version_r18", "webgl_version_code")
    return Deployment(manifest, path + "/", _number(resource.get("version")),
                      _number(resource.get("notinit_version")), {k: _number(versions[k]) for k in fields if k in versions})


def validate_catalog(name, data):
    entries = data.get("d") if isinstance(data, dict) else None
    if not isinstance(entries, list) or not entries or any(not isinstance(r, dict) for r in entries):
        raise ValueError("SOURCE_CATALOG_EMPTY_OR_INVALID")
    keys = [r.get("n") for r in entries]
    for key in keys:
        safe_key(key)
    if name == "master" and keys != ["master.dmm"]:
        raise ValueError("SOURCE_MASTER_CATALOG")
    if name == "advvoice" and any(not key.endswith("_voice.dmm") for key in keys):
        raise ValueError("SOURCE_ADVVOICE_CATALOG")
    if name == "assetbundle" and all(k == "master.dmm" or k.endswith("_voice.dmm") for k in keys):
        raise ValueError("SOURCE_ASSETBUNDLE_CATALOG")


def observe(client, names, *, inventory_dir=None):
    deployment = resolve(client)
    catalogs = {}
    for name in names:
        url = deployment.catalog(name)
        if inventory_dir is None:
            catalog = fetch_json(client, url, params=deployment.params())
        else:
            # Preserve the unlimited streaming/custody contract of the All lane.
            # The digest here covers received bytes, not canonical JSON.
            target = inventory_dir / (uuid.uuid4().hex + '.download')
            receipt = fetch_file(client, url, target, params=deployment.params())
            path = inventory_dir / (name + '.' + receipt['sha256'] + '.json')
            if path.is_symlink():
                raise ValueError('SOURCE_REPARSE_PATH')
            if path.exists() and hashlib.sha256(path.read_bytes()).hexdigest() == receipt['sha256']:
                target.unlink()
            else:
                os.replace(target, path)
            catalog = json.loads(path.read_bytes())
        validate_catalog(name, catalog)
        catalogs[name] = catalog
    # Ignore request timestamps and unrelated platforms. An update during the
    # catalog reads must not create a mixed inventory or deletion candidates.
    if resolve(client) != deployment:
        raise ValueError("SOURCE_DEPLOYMENT_CHANGED")
    return deployment, catalogs
