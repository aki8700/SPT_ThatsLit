import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';
import { validate } from './verify.mjs';

const load = () => JSON.parse(readFileSync('ThatsLit.Core/Packed/default.thatslitcompat.json', 'utf8'));
test('rejects duplicate identifiers', () => {
  const config = load();
  config.devices.push(config.devices[0]);
  assert.throws(() => validate(config), /duplicate ID/);
});
test('rejects stale references', () => {
  const config = load();
  config.devices[0].template = 'missing';
  assert.throws(() => validate(config), /unknown template/);
});
