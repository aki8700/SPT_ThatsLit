import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { readFileSync, readdirSync } from 'node:fs';
import { pathToFileURL } from 'node:url';

export function validate(config) {
  assert.equal(config.protocol, 1);
  assert(Number.isSafeInteger(config.priority));
  for (const [collection, key] of Object.entries({
    scopes: 'scopeTemplates', goggles: 'goggleTemplates',
    devices: 'deviceTemplates', extraDevices: 'deviceTemplates',
  })) {
    const templates = new Set();
    for (const item of config[key]) {
      assert(typeof item.name === 'string' && item.name.trim());
      assert(!templates.has(item.name), 'duplicate template in ' + key);
      templates.add(item.name);
    }
    const ids = new Set();
    for (const item of config[collection]) {
      assert(typeof item.id === 'string' && item.id.trim());
      assert(!ids.has(item.id), 'duplicate ID in ' + collection);
      ids.add(item.id);
      assert(templates.has(item.template), 'unknown template in ' + collection);
    }
  }
}

if (import.meta.url === pathToFileURL(process.argv[1]).href) {
  const dir = 'ThatsLit.Core/Packed/';
  const files = readdirSync(dir).filter(name => name.endsWith('.thatslitcompat.json'));
  for (const required of ['default', 'empty']) assert(files.includes(required + '.thatslitcompat.json'));
  for (const file of files) validate(JSON.parse(readFileSync(dir + file, 'utf8')));
  console.log(files.length, 'configuration files checked');
  execFileSync(process.execPath, ['--test', 'scripts/config.test.mjs'], { stdio: 'inherit' });
  if (process.argv[2] !== '--config-only') {
    assert(process.env.EFTPath, 'Full build requires EFTPath and the local game assemblies');
    execFileSync('dotnet', ['build', 'ThatsLit.sln', '-c', 'Release'], { stdio: 'inherit' });
  }
}
