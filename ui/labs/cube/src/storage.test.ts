import { expect, it } from 'vitest';
import { DEFAULT_SETTINGS, fromStored } from './storage';

it('reads settings stored before auto-fill had more than the chains to offer', () => {
  expect(fromStored({ chains: true }).autofill).toBe('chains');
  expect(fromStored({ chains: false }).autofill).toBe('off');
  expect(fromStored({ chains: false, autofill: 'singles' }).autofill).toBe('singles');
  expect(fromStored({})).toEqual(DEFAULT_SETTINGS);
  expect('chains' in fromStored({ chains: true })).toBe(false);
});
