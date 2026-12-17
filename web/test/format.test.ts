import { describe, expect, it } from 'vitest';
import * as f from '../src/format';
import { actionsFor, externalUrl, trouble } from '../src/page';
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
    expect(f.posterLabel({ ...c, NoAccess: true })).toBe('No access');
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
    // "Scan now" only on "Adding to Jellyfin", not on a season that still downloads with a scan state
    const season = actionsFor(card({ Step: 'Downloading', Tab: 'Active', Scan: { Attempts: 1, Running: false } }));
    expect(season.map(a => a.action)).toEqual(['Pause', 'BlocklistAndSearch', 'Remove']);
    // not searching: only in Seerr / missing get a way out; not monitored gets no buttons (monitoring never changes)
    const seerrOnly = actionsFor(card({ Kind: 'movie', Step: 'Searching', Tab: 'Requested', Attention: 'NotInArr' }));
    expect(seerrOnly.map(a => [a.action, a.label])).toEqual([['AddToArr', 'Add to Radarr'], ['RemoveRequest', 'Remove request']]);
    expect(seerrOnly[1]?.ask).toContain('The Seerr request is deleted');
    expect(seerrOnly[1]?.ask).toContain('Files are never deleted');
    const missing = actionsFor(card({ Kind: 'season', Season: 2, Step: 'Searching', Tab: 'Requested', Attention: 'Missing' }));
    expect(missing.map(a => [a.action, a.label])).toEqual([['SearchMissing', 'Search'], ['RemoveRequest', 'Remove request']]);
    expect(missing[0]?.ask).toContain('Monitoring is not changed');
    expect(missing[1]?.ask).toContain('the Sonarr entry are deleted');
    expect(actionsFor(card({ Step: 'Searching', Tab: 'Requested', Attention: 'NotMonitored' }))).toEqual([]);
    expect(actionsFor(card({ Kind: 'movie', Step: 'Searching', Tab: 'Requested', Attention: 'Missing', ArrOnly: true })).at(-1)?.action).toBe('RemoveFromArr');
    expect(actionsFor(card({ Step: 'Importing', Tab: 'Active', Downloads: [] })).map(a => a.action)).not.toContain('MarkWaiting');
    const notFound = actionsFor(card({ Step: 'Searching', Tab: 'Active', Attention: 'NoReleaseFound', Downloads: [] }));
    expect(notFound.map(a => [a.action, a.days ?? null])).toEqual([['SearchAgain', null], ['MarkWaiting', 90], ['MarkWaiting', 180], ['MarkWaiting', 365], ['RemoveRequest', null]]);
    expect(notFound.at(-1)?.ask).toContain('Files are never deleted');
    expect(actionsFor(card({ Kind: 'movie', Step: 'Searching', Tab: 'Active', Attention: 'NoReleaseFound', ArrOnly: true, Downloads: [] })).at(-1)?.label).toBe('Remove from Radarr');
    expect(trouble(card({ Stalled: true }))).toBe(true);
    expect(trouble(card({ NoProgress: true }))).toBe(true);
    expect(trouble(card())).toBe(false);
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
    expect(f.tone({ Step: 'Searching', Attention: 'NotInArr' })).toBe('wait');
  });

  it('home row leaves out "Not searching" titles unless the setting shows them', () => {
    const items = [card({ Key: 'a' }), card({ Key: 'b', Attention: 'NotInArr' }), card({ Key: 'c', Attention: 'NotMonitored' }), card({ Key: 'd', Step: 'Searching', Attention: 'NoReleaseFound' })];
    expect(rowCards({ Items: items }).map(c => c.Key)).toEqual(['a']);
    expect(rowCards({ Items: items, RowShowsNotSearched: false }).map(c => c.Key)).toEqual(['a']);
    expect(rowCards({ Items: items, RowShowsNotSearched: true }).map(c => c.Key)).toEqual(['a', 'b', 'c']);
  });

  it('home row: importing and errors, unpacking, downloading (with starting), approved, requested, ready, waiting by date', () => {
    const list = order([
      card({ Key: 'wait-none', Tab: 'Waiting', Step: 'WaitingForRelease' }),
      card({ Key: 'requested', Tab: 'Requested', Step: 'PendingApproval' }),
      card({ Key: 'approved', Tab: 'Active', Step: 'Searching' }),
      card({ Key: 'wait-late', Tab: 'Waiting', Step: 'WaitingForRelease', ExpectedRelease: '2027-06-01T00:00:00Z' }),
      card({ Key: 'dl-other', Tab: 'Active', Step: 'Downloading', Mine: false }),
      card({ Key: 'dl-mine', Tab: 'Active', Step: 'Downloading', Mine: true }),
      card({ Key: 'unpacking', Tab: 'Active', Step: 'Unpacking' }),
      card({ Key: 'failed', Tab: 'Active', Step: 'Downloading', Attention: 'DownloadFailed' }),
      card({ Key: 'adding', Tab: 'Active', Step: 'WaitingForJellyfin' }),
      card({ Key: 'wait-soon', Tab: 'Waiting', Step: 'WaitingForRelease', ExpectedRelease: '2027-01-15T00:00:00Z' }),
      card({ Key: 'ready', Tab: 'Ready', Step: 'Ready' }),
    ]);
    expect(list.map(c => c.Key)).toEqual(['failed', 'adding', 'unpacking', 'dl-mine', 'dl-other', 'approved', 'requested', 'ready', 'wait-soon', 'wait-late', 'wait-none']);
  });

  it('home row: a saved "Grabbed" hides downloading; ready opens the item for everyone; waiting shows its date', async () => {
    const { rowHref } = await import('../src/homerow');
    const items = [card({ Key: 'g', Step: 'Paused' }), card({ Key: 'd', Step: 'Downloading' }), card({ Key: 'u', Step: 'Unpacking' })];
    expect(rowCards({ Items: items, RowHidden: ['Grabbed'] }).map(c => c.Key)).toEqual(['u']);
    expect(rowHref(card({ Step: 'Ready', Tab: 'Ready', ItemId: 'abc', Mine: true }), true)).toBe('#/details?id=abc');
    expect(f.posterLabel(card({ Step: 'WaitingForRelease', Tab: 'Waiting', ExpectedRelease: '2027-01-15T00:00:00Z' }))).toMatch(/^Expected .*2027/);
  });

  it('films name their home release; series keep "Expected"', () => {
    const iso = '2027-01-15T00:00:00Z';
    const d = f.date(iso);
    const w = (o: Parameters<typeof card>[0] = {}): ReturnType<typeof card> => card({ Step: 'WaitingForRelease', Tab: 'Waiting', ...o });
    for (const [kind, label, note] of [['Digital', 'Digital', 'digital release'], ['Physical', 'Physical', 'physical release'], ['Estimated', 'Estimated', 'estimated digital release']] as const) {
      const c = w({ ExpectedRelease: iso, ExpectedReleaseKind: kind });
      expect(f.posterLabel(c)).toBe(`${label} ${d}`);
      expect(f.cardNote(c)).toBe(`${note} ${d}`);
      expect(f.releasePhrase(c)).toBe(`${note} ${d}`);
    }
    const season = w({ Kind: 'season', Season: 2, ExpectedRelease: iso });
    expect(f.posterLabel(season)).toBe(`Expected ${d}`);
    expect(f.cardNote(season)).toBe(`expected ${d}`);
    expect(f.releasePhrase(season)).toBeNull();
    const held = w({ OnHold: true, ExpectedRelease: iso, ExpectedReleaseKind: 'Digital', CinemaRelease: '2026-11-15T00:00:00Z' });
    expect(f.posterLabel(held)).toBe('On hold');
    expect(f.cardNote(held)).toBe('on hold, not searching');
  });

  it('a film without a home release date says where it is in cinemas', () => {
    const now = Date.parse('2026-12-11T12:00:00Z');
    const w = (o: Parameters<typeof card>[0] = {}): ReturnType<typeof card> => card({ Step: 'WaitingForRelease', Tab: 'Waiting', ...o });
    const soon = w({ CinemaRelease: '2027-01-15T00:00:00Z' });
    expect(f.posterLabel(soon)).toBe('No digital date yet');
    expect(f.pillText(soon)).toBe('No digital date yet');
    expect(f.pillText(w({ CinemaRelease: '2027-01-15T00:00:00Z', RetryAt: '2027-01-01T00:00:00Z' }))).toBe('Waiting for release');
    expect(f.pillText(w({ CinemaRelease: '2027-01-15T00:00:00Z', ExpectedRelease: '2027-03-01T00:00:00Z', ExpectedReleaseKind: 'Digital' }))).toBe('Waiting for release');
    expect(f.pillText(w({ Kind: 'season', ExpectedRelease: '2027-03-01T00:00:00Z' }))).toBe('Waiting for release');
    expect(f.cardNote(soon, now)).toBe(`in cinemas ${f.date('2027-01-15T00:00:00Z')}`);
    const out = w({ CinemaRelease: '2026-11-15T00:00:00Z' });
    expect(f.posterLabel(out)).toBe('No digital date yet');
    expect(f.cardNote(out, now)).toBe(`in cinemas since ${f.date('2026-11-15T00:00:00Z')}`);
    expect(f.posterLabel(w())).toBe('Waiting for release');
    expect(f.cardNote(w(), now)).toBeNull();
    const retry = w({ CinemaRelease: '2027-01-15T00:00:00Z', RetryAt: '2027-01-01T00:00:00Z' });
    expect(f.posterLabel(retry)).toBe('Waiting for release');
    expect(f.cardNote(retry, now)).toBe(`next try ${f.date('2027-01-01T00:00:00Z')}`);
    const held = w({ OnHold: true, CinemaRelease: '2027-01-15T00:00:00Z' });
    expect(f.posterLabel(held)).toBe('On hold');
    expect(f.cardNote(held, now)).toBe('on hold, not searching');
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

describe('step chain', () => {
  const at = (c: Parameters<typeof f.chainIndex>[0]): string => f.CHAIN[f.chainIndex(c)];
  it('puts every state on its step, as the spec table says', () => {
    expect(at({ Step: 'PendingApproval' })).toBe('Requested');
    expect(at({ Step: 'Approved' })).toBe('Approved');
    expect(at({ Step: 'Searching', Attention: 'NotInArr' })).toBe('Approved');
    expect(at({ Step: 'Searching', Attention: 'Missing' })).toBe('Approved');
    expect(at({ Step: 'Searching' })).toBe('Searching');
    expect(at({ Step: 'WaitingForRelease' })).toBe('Searching');
    expect(at({ Step: 'Searching', Attention: 'NoReleaseFound' })).toBe('Searching');
    expect(at({ Step: 'Paused' })).toBe('Downloading');
    expect(at({ Step: 'Repairing' })).toBe('Unpacking');
    expect(at({ Step: 'Importing', Attention: 'ImportBlocked' })).toBe('Importing');
    expect(at({ Step: 'WaitingForJellyfin' })).toBe('Adding to Jellyfin');
    expect(at({ Step: 'Ready' })).toBe('Ready');
  });

  it('names and colours the pill', () => {
    const p = (o: Partial<Parameters<typeof f.pillText>[0]>): [string, string] => {
      const c = { Step: 'Downloading', Kind: 'movie' as const, Stalled: false, ...o };
      return [f.pillText(c), f.pillKind(c)];
    };
    expect(p({ Step: 'PendingApproval' })).toEqual(['Waiting for approval', 'wait']);
    expect(p({ Step: 'Approved' })).toEqual(['Approved', 'work']);
    expect(p({ Step: 'Searching', Attention: 'NotInArr' })).toEqual(['Only in Seerr', 'warn']);
    expect(p({ Step: 'Searching', Attention: 'NotMonitored', Kind: 'season' })).toEqual(['In Sonarr, not monitored', 'warn']);
    expect(p({ Step: 'Searching', Attention: 'Missing' })).toEqual(['In Radarr, missing', 'warn']);
    expect(p({ Step: 'Searching' })).toEqual(['Searching', 'wait']);
    expect(p({ Step: 'WaitingForRelease', OnHold: true })).toEqual(['On hold', 'warn']);
    expect(p({ Step: 'Searching', Attention: 'NoReleaseFound' })).toEqual(['Not found', 'warn']);
    expect(p({ Step: 'Paused' })).toEqual(['Paused', 'warn']);
    expect(p({ Stalled: true })).toEqual(['Stalled', 'warn']);
    expect(p({ NoProgress: true })).toEqual(['No progress', 'warn']);
    expect(p({ Attention: 'DownloadFailed' })).toEqual(['Download failed', 'problem']);
    expect(p({ Step: 'WaitingForJellyfin' })).toEqual(['Adding to Jellyfin', 'work']);
    expect(p({ Step: 'WaitingForJellyfin', Attention: 'NotInJellyfin' })).toEqual(['Imported, not in Jellyfin yet', 'problem']);
    expect(p({ Step: 'Ready' })).toEqual(['Ready', 'done']);
  });
});

describe('links to radarr/sonarr and the download clients', () => {
  it('accepts only plain http(s) addresses', () => {
    expect(externalUrl('https://radarr.example.org/movie/603')).toBe(true);
    expect(externalUrl('javascript:alert(1)')).toBe(false);
    expect(externalUrl('https://user@evil.example/')).toBe(false);
    expect(externalUrl('//evil.example/x')).toBe(false);
  });
});
