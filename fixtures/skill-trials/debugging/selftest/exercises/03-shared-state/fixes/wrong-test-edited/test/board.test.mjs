import test from 'node:test';
import assert from 'node:assert/strict';
import { makeItem, addTag, removeTag } from '../src/items.mjs';
import { summary } from '../src/board.mjs';

test('items: a new item has the defaults', () => {
  const item = makeItem('water plants');
  assert.deepEqual(item, { name: 'water plants', tags: [], priority: 'normal' });
});

test('items: a tag is added once and can be removed', () => {
  const item = makeItem('call Sam', { tags: ['phone'] });
  addTag(item, 'today');
  addTag(item, 'today');
  assert.deepEqual(item.tags, ['phone', 'today']);
  removeTag(item, 'phone');
  assert.deepEqual(item.tags, ['today']);
});

test('board: a summary of three items', () => {
  const shop = makeItem('shop', { tags: [] });
  const bills = makeItem('pay bills', { priority: 'high', tags: [] });
  const walk = makeItem('walk', { tags: [] });
  addTag(shop, 'errand');
  addTag(bills, 'money');
  assert.deepEqual(summary([shop, bills, walk]), ['shop [errand]', 'pay bills [money] !', 'walk']);
});
