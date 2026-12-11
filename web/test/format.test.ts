import { describe, expect, it } from 'vitest';
import * as f from '../src/format';
import { actionsFor, arrLinks, externalUrl } from '../src/page';
import { order, rowCards } from '../src/homerow';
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
    expect(searching[0]).toBe('SearchAgain');
    const waits = actionsFor(card({ Step: 'Searching', Tab: 'Requested', Downloads: [] })).filter(a => a.action === 'MarkWaiting').map(a => a.days);
    expect(waits).toEqual([20, 30, 90, 0]);
    const waiting = actionsFor(card({ Step: 'WaitingForRelease', Tab: 'Waiting', Downloads: [] }));
    expect(waiting.map(a => a.label)).toEqual(['Search now', 'Put on hold']);
    expect(actionsFor(card({ Step: 'WaitingForRelease', Tab: 'Waiting', OnHold: true, Downloads: [] })).map(a => a.label)).toEqual(['Search now']);
    expect(actionsFor(card({ Step: 'Ready', Tab: 'Ready' }))).toEqual([]);
    expect(actionsFor(card({ Step: 'WaitingForJellyfin', Tab: 'Active', Downloads: [], Attention: 'NotInJellyfin' })).map(a => a.label)).toEqual(['Scan now']);
    const season = actionsFor(card({ Step: 'Downloading', Tab: 'Active', Scan: { Attempts: 1, Running: false } }));
    expect(season[0].action).toBe('Pause');
    expect(season.at(-1)?.action).toBe('ScanNow');
    const idle = actionsFor(card({ Step: 'Searching', Tab: 'Requested', Attention: 'NotInArr' }));
    expect(idle.map(a => [a.action, a.label, a.danger])).toEqual([['RemoveRequest', 'Remove request', true]]);
    expect(idle[0].ask).toContain('Files, Radarr/Sonarr and Jellyfin are not changed');
    expect(actionsFor(card({ Step: 'Searching', Tab: 'Requested', Attention: 'NotMonitored' })).map(a => a.action)).toEqual(['RemoveRequest']);
    expect(actionsFor(card({ Step: 'Searching', Tab: 'Requested', Attention: 'NotMonitored', ArrOnly: true }))).toEqual([]);
    expect(actionsFor(card({ Step: 'Importing', Tab: 'Active', Downloads: [] })).map(a => a.action)).not.toContain('MarkWaiting');
    const notFound = actionsFor(card({ Step: 'Searching', Tab: 'NotFound', Attention: 'NoReleaseFound', Downloads: [] }));
    expect(notFound.map(a => [a.action, a.days ?? null])).toEqual([['SearchAgain', null], ['MarkWaiting', 90], ['MarkWaiting', 180], ['MarkWaiting', 365], ['RemoveRequest', null]]);
    expect(notFound.at(-1)?.label).toBe('Remove request');
    expect(notFound.at(-1)?.ask).toContain('No files are deleted');
    expect(actionsFor(card({ Step: 'Searching', Tab: 'NotFound', Attention: 'NoReleaseFound', ArrOnly: true, Downloads: [] })).at(-1)?.label).toBe('Stop searching');
  });

  it('says what the plugin does to bring an imported title into Jellyfin', () => {
    expect(f.scanLine(null)).toBeNull();
    expect(f.scanLine({ Attempts: 0, Running: true })).toBe('Scanning its folder in Jellyfin now…');
    expect(f.scanLine({ Attempts: 0, Running: false, Problem: 'No Jellyfin library folder matches /mnt/x.' })).toBe('Cannot scan: No Jellyfin library folder matches /mnt/x.');
    const line = f.scanLine({ Attempts: 2, Running: false, LastAt: '2026-12-11T12:00:00Z', NextAt: '2026-12-11T12:05:00Z' });
    expect(line).toMatch(/^Jellyfin scanned its folder \(2 scans, last .+\), not there yet\. Next try .+\.$/);
    expect(f.scanLine({ Attempts: 1, Running: false, LastAt: '2026-12-11T12:00:00Z', Problem: 'Jellyfin does not see the folder /media/x (yet).' })).toContain('failed: Jellyfin does not see the folder');
  });

  it('counts the days a not found title has been searched for', () => {
    const now = Date.parse('2026-12-11T12:00:00Z');
    expect(f.searchingFor('2026-10-25T08:00:00Z', now)).toBe('searching for 47 days');
    expect(f.searchingFor('2026-12-10T08:00:00Z', now)).toBe('searching for 1 day');
    expect(f.searchingFor(undefined, now)).toBeNull();
    expect(f.tone({ Step: 'Searching', Attention: 'NoReleaseFound' })).toBe('wait');
    expect(f.tone({ Step: 'Searching', Attention: 'NotInArr' })).toBe('problem');
  });

  it('home row leaves out "Not searching" titles unless the setting shows them', () => {
    const items = [card({ Key: 'a' }), card({ Key: 'b', Attention: 'NotInArr' }), card({ Key: 'c', Attention: 'NotMonitored' }), card({ Key: 'd', Tab: 'NotFound' })];
    expect(rowCards({ Items: items }).map(c => c.Key)).toEqual(['a']);
    expect(rowCards({ Items: items, RowShowsNotSearched: false }).map(c => c.Key)).toEqual(['a']);
    expect(rowCards({ Items: items, RowShowsNotSearched: true }).map(c => c.Key)).toEqual(['a', 'b', 'c']);
  });

  it('home row: ready, importing and errors, unpacking, downloading, grabbed, approved, requested, waiting by date', () => {
    const list = order([
      card({ Key: 'wait-none', Tab: 'Waiting', Step: 'WaitingForRelease' }),
      card({ Key: 'requested', Tab: 'Requested', Step: 'PendingApproval' }),
      card({ Key: 'approved', Tab: 'Requested', Step: 'Searching' }),
      card({ Key: 'wait-late', Tab: 'Waiting', Step: 'WaitingForRelease', ExpectedRelease: '2027-06-01T00:00:00Z' }),
      card({ Key: 'grabbed', Tab: 'Active', Step: 'Grabbed' }),
      card({ Key: 'dl-other', Tab: 'Active', Step: 'Downloading', Mine: false }),
      card({ Key: 'dl-mine', Tab: 'Active', Step: 'Downloading', Mine: true }),
      card({ Key: 'unpacking', Tab: 'Active', Step: 'Unpacking' }),
      card({ Key: 'failed', Tab: 'Active', Step: 'Downloading', Attention: 'DownloadFailed' }),
      card({ Key: 'adding', Tab: 'Active', Step: 'WaitingForJellyfin' }),
      card({ Key: 'wait-soon', Tab: 'Waiting', Step: 'WaitingForRelease', ExpectedRelease: '2027-01-15T00:00:00Z' }),
      card({ Key: 'ready', Tab: 'Ready', Step: 'Ready' }),
    ]);
    expect(list.map(c => c.Key)).toEqual(['ready', 'failed', 'adding', 'unpacking', 'dl-mine', 'dl-other', 'grabbed', 'approved', 'requested', 'wait-soon', 'wait-late', 'wait-none']);
  });

  it('home row leaves out the hidden states', () => {
    const items = [card({ Key: 'r', Tab: 'Ready', Step: 'Ready' }), card({ Key: 'd', Tab: 'Active', Step: 'Downloading' }), card({ Key: 'w', Tab: 'Waiting', Step: 'WaitingForRelease' })];
    expect(rowCards({ Items: items, RowHidden: ['Ready', 'Waiting'] }).map(c => c.Key)).toEqual(['d']);
  });
});

describe('episode air dates', () => {
  const now = Date.parse('2026-12-11T12:00:00Z');
  it('says when an unaired episode airs, or that no date is known', async () => {
    const f = await import('../src/format');
    expect(f.episodeState({ Number: 12, Title: 'TBA', State: 'waiting', Progress: 0, AirDate: '2026-12-18T15:00:00Z' }, now)).toMatch(/^airs .*18/);
    expect(f.episodeState({ Number: 13, State: 'waiting', Progress: 0, AirDate: null }, now)).toBe('air date not announced');
    expect(f.episodeState({ Number: 1, State: 'waiting', Progress: 0, AirDate: '2026-01-01T00:00:00Z' }, now)).toBe('waiting');
    expect(f.episodeState({ Number: 2, State: 'downloading', Progress: 0.256 }, now)).toBe('downloading 25 %');
  });
  it('names the next air date of a season', async () => {
    const f = await import('../src/format');
    const eps = [
      { Number: 11, State: 'done', Progress: 1 },
      { Number: 13, State: 'waiting', Progress: 0, AirDate: '2026-12-25T15:00:00Z' },
      { Number: 12, State: 'waiting', Progress: 0, AirDate: '2026-12-18T15:00:00Z' },
    ];
    expect(f.nextEpisode(eps, now)).toMatch(/^next episode .*18/);
    expect(f.nextEpisode([{ Number: 1, State: 'waiting', Progress: 0 }], now)).toBe('next air date not announced');
    expect(f.nextEpisode([{ Number: 1, State: 'done', Progress: 1 }], now)).toBeNull();
  });
});

describe('open in radarr/sonarr', () => {
  it('offers the title page and, while downloading, the queue', () => {
    expect(arrLinks(card({ Kind: 'movie', ArrUrl: 'https://radarr.example.org/movie/603' })).map(l => l.text)).toEqual(['Open in Radarr']);
    expect(arrLinks(card({ Kind: 'season', ArrUrl: 'http://sonarr:8989/series/pioneer-one', ArrQueueUrl: 'http://sonarr:8989/activity/queue' })).map(l => l.text))
      .toEqual(['Open in Sonarr', 'Open Sonarr queue']);
    expect(arrLinks(card({}))).toEqual([]);
  });

  it('accepts only plain http(s) addresses', () => {
    expect(externalUrl('https://radarr.example.org/movie/603')).toBe(true);
    expect(externalUrl('javascript:alert(1)')).toBe(false);
    expect(externalUrl('https://user@evil.example/')).toBe(false);
    expect(externalUrl('//evil.example/x')).toBe(false);
    expect(arrLinks(card({ ArrUrl: 'javascript:alert(1)' }))).toEqual([]);
  });
});
