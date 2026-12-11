import { describe, expect, it } from 'vitest';
import * as f from '../src/format';
import { actionsFor } from '../src/page';
import { order } from '../src/homerow';
import { card } from './fixtures';

describe('format', () => {
  it('labels sizes and time left', () => {
    expect(f.sizeLine(card())).toBe('2.0 GB of 4.8 GB');
    expect(f.timeNote(card())).toBe('6 min left');
    expect(f.duration(3 * 3600 + 5 * 60)).toBe('3 h 5 min');
  });

  it('shows unpack time only as an estimate and nothing while repairing', () => {
    expect(f.timeNote(card({ Step: 'Unpacking', EtaSeconds: 240 }))).toBe('about 4 min (estimate)');
    expect(f.timeNote(card({ Step: 'Unpacking', EtaSeconds: undefined }))).toBeNull();
    expect(f.timeNote(card({ Step: 'Repairing', EtaSeconds: 240 }))).toBeNull();
  });

  it('season lines keep at most two states and never say missing', () => {
    const s = f.seasonLines({ Done: 6, Total: 10, States: [{ State: 'done', Count: 6 }, { State: 'missing', Count: 2 }, { State: 'downloading', Count: 1 }, { State: 'searching', Count: 1 }] });
    expect(s).toEqual({ count: '6 of 10 episodes done', states: '6 done · 1 downloading' });
  });

  it('problems win over the step and colour as problems', () => {
    const c = card({ Attention: 'ImportBlocked' });
    expect(f.posterLabel(c)).toBe('Import needs attention');
    expect(f.tone(c)).toBe('problem');
  });

  it('normalises ids the way cards carry them', () => {
    expect(f.normId('11111111-2222-3333-4444-555555555555')).toBe('11111111222233334444555555555555');
  });

  it('offers the right admin actions per state', () => {
    expect(actionsFor(card({ Step: 'PendingApproval', Tab: 'Requested' })).map(a => a.action)).toEqual(['Approve', 'Decline']);
    expect(actionsFor(card({ Downloads: [{ Client: 'SABnzbd' }] })).map(a => a.action)).toEqual(['Pause', 'BlocklistAndSearch', 'Remove']);
    expect(actionsFor(card({ Step: 'Paused', Downloads: [{}] })).map(a => a.action)[0]).toBe('Resume');
    const searching = actionsFor(card({ Step: 'Searching', Tab: 'Requested', Downloads: [] })).map(a => a.action);
    expect(searching).toContain('SearchAgain');
    expect(searching.filter(a => a === 'MarkWaiting')).toHaveLength(3);
    expect(actionsFor(card({ Step: 'Ready', Tab: 'Ready' }))).toEqual([]);
  });

  it('home row puts own titles first and ready ones last', () => {
    const list = order([card({ Key: 'a', Mine: false }), card({ Key: 'b', Tab: 'Ready', Step: 'Ready' }), card({ Key: 'c' })]);
    expect(list.map(c => c.Key)).toEqual(['c', 'a', 'b']);
  });
});
