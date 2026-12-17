import type { Card, Episode, Summary } from './types';

const STEP: Record<string, string> = {
  PendingApproval: 'Waiting for approval',
  Searching: 'Searching',
  Approved: 'Approved',
  WaitingForRelease: 'Waiting for release',
  Downloading: 'Downloading',
  Paused: 'Paused',
  Verifying: 'Verifying',
  Repairing: 'Repairing',
  Unpacking: 'Unpacking',
  Importing: 'Importing',
  WaitingForJellyfin: 'Adding to Jellyfin',
  Ready: 'Ready',
};

const ATTENTION: Record<string, string> = {
  DownloadFailed: 'Download failed',
  ImportBlocked: 'Import needs attention',
  NoReleaseFound: 'Not found',
  ClientUnavailable: 'Download client not reachable',
  ArrUnavailable: 'Radarr or Sonarr not reachable',
  NotInJellyfin: 'Imported, not in Jellyfin yet',
  NotInArr: 'Only in Seerr',
  NotMonitored: 'Not monitored',
  Missing: 'Missing',
};

/** Radarr/Sonarr will not search for this card (it is not there, not monitored, or never searched). */
export function notSearched(c: { Attention?: string | null }): boolean {
  return c.Attention === 'NotInArr' || c.Attention === 'NotMonitored' || c.Attention === 'Missing';
}

/** Searched longer than NotFoundAfterDays: shown on Active in the "Not found" section. */
export function notFound(c: { Attention?: string | null }): boolean {
  return c.Attention === 'NoReleaseFound';
}

/** Radarr for films, Sonarr for seasons. */
export function arrName(c: Pick<Card, 'Kind'>): 'Radarr' | 'Sonarr' {
  return c.Kind === 'movie' ? 'Radarr' : 'Sonarr';
}

/** The chain shown on a card, in order. */
export const CHAIN = ['Requested', 'Approved', 'Searching', 'Downloading', 'Unpacking', 'Importing', 'Adding to Jellyfin', 'Ready'] as const;

/** Hover text per step. */
export const CHAIN_HELP: Record<(typeof CHAIN)[number], string> = {
  Requested: 'Someone asked for it in Seerr',
  Approved: 'Approved in Seerr and passed on to Radarr/Sonarr',
  Searching: 'Radarr/Sonarr is looking for a release',
  Downloading: 'A release was picked; the download client is downloading it',
  Unpacking: 'The download client checks, repairs and unpacks the files',
  Importing: 'Radarr/Sonarr moves the finished file into the library folder',
  'Adding to Jellyfin': 'Jellyfin scans that library and adds the title',
  Ready: 'In Jellyfin and ready to play',
};

export function stepLabel(step: string): string {
  return STEP[step] ?? step;
}

export function attentionLabel(reason: string | undefined): string | null {
  return reason ? ATTENTION[reason] ?? 'Needs attention' : null;
}

/** Index in CHAIN that the card has reached; titles Radarr/Sonarr does not search for sit at Approved. */
export function chainIndex(c: Pick<Card, 'Step' | 'Attention'>): number {
  if (notSearched(c) && c.Step !== 'PendingApproval') return 1;
  switch (c.Step) {
    case 'PendingApproval': return 0;
    case 'Approved': return 1;
    case 'Searching': case 'WaitingForRelease': return 2;
    case 'Downloading': case 'Paused': return 3;
    case 'Verifying': case 'Repairing': case 'Unpacking': return 4;
    case 'Importing': return 5;
    case 'WaitingForJellyfin': return 6;
    case 'Ready': return 7;
    default: return 0;
  }
}

/** A film that waits with a cinema date but no digital or physical date yet (and no "search again" date). */
export function awaitsDigital(c: Pick<Card, 'Step' | 'OnHold' | 'ExpectedRelease' | 'RetryAt' | 'CinemaRelease'>): boolean {
  return c.Step === 'WaitingForRelease' && !c.OnHold && !date(c.ExpectedRelease) && !c.RetryAt && !!date(c.CinemaRelease);
}

/** The word in the current step's pill. */
export function pillText(c: Pick<Card, 'Step' | 'Attention' | 'Kind' | 'OnHold' | 'Stalled' | 'NoProgress' | 'ExpectedRelease' | 'RetryAt' | 'CinemaRelease'>): string {
  if (c.Attention === 'NotMonitored') return `In ${arrName(c)}, not monitored`;
  if (c.Attention === 'Missing') return `In ${arrName(c)}, missing`;
  return attentionLabel(c.Attention) ?? (c.OnHold ? 'On hold' : c.Stalled ? 'Stalled' : c.NoProgress ? 'No progress'
    : awaitsDigital(c) ? 'No digital date yet' : stepLabel(c.Step));
}

/** The pill's colour: problem (red), warn (amber), or the step's tone. */
export function pillKind(c: Pick<Card, 'Step' | 'Attention' | 'OnHold' | 'Stalled' | 'NoProgress'>): 'problem' | 'warn' | 'done' | 'work' | 'wait' {
  if (c.Attention && !notFound(c) && !notSearched(c)) return 'problem';
  if (notFound(c) || notSearched(c) || c.Step === 'Paused' || c.OnHold || c.Stalled || c.NoProgress) return 'warn';
  return tone(c);
}

/** Kind of step for colouring: work, wait, done or problem. */
export function tone(c: Pick<Card, 'Step' | 'Attention'>): 'problem' | 'done' | 'work' | 'wait' {
  if (notFound(c) || notSearched(c)) return 'wait'; // slow states, not errors
  if (c.Attention) return 'problem';
  if (c.Step === 'Ready') return 'done';
  if (['PendingApproval', 'Searching', 'WaitingForRelease', 'Paused'].includes(c.Step)) return 'wait';
  // Approved (not yet in Radarr/Sonarr) is work in progress
  return 'work';
}

export function bytes(n: number): string {
  if (!n || n < 0) return '0 MB';
  const gb = n / 1024 ** 3;
  if (gb >= 1) return `${gb.toFixed(gb >= 10 ? 0 : 1)} GB`;
  return `${Math.max(1, Math.round(n / 1024 ** 2))} MB`;
}

export function sizeLine(c: Pick<Card, 'TotalBytes' | 'LeftBytes'>): string | null {
  if (!c.TotalBytes) return null;
  return `${bytes(c.TotalBytes - c.LeftBytes)} of ${bytes(c.TotalBytes)}`;
}

export function duration(sec: number): string {
  if (sec < 60) return 'less than a minute';
  const min = Math.round(sec / 60);
  if (min < 60) return `${min} min`;
  const hrs = Math.floor(min / 60);
  const rest = min % 60;
  return rest ? `${hrs} h ${rest} min` : `${hrs} h`;
}

/** Right-hand note: time left, an honest estimate, or nothing. */
export function timeNote(c: Pick<Card, 'Step' | 'EtaSeconds' | 'Stalled'>): string | null {
  if (c.Stalled) return 'stalled';
  if (c.Step === 'Repairing') return null;
  if (c.EtaSeconds == null) return null;
  if (c.Step === 'Unpacking') return `about ${duration(c.EtaSeconds)} (estimate)`;
  if (c.Step === 'Downloading') return `${duration(c.EtaSeconds)} left`;
  return null;
}

/** "searching for 47 days" on a Not found card. */
export function searchingFor(since: string | undefined, now = Date.now()): string | null {
  const t = since ? new Date(since).getTime() : NaN;
  if (Number.isNaN(t)) return null;
  const days = Math.max(0, Math.floor((now - t) / 86_400_000));
  return `searching for ${days} day${days === 1 ? '' : 's'}`;
}

export function date(iso: string | undefined): string | null {
  if (!iso) return null;
  const d = new Date(iso);
  return Number.isNaN(d.getTime()) ? null : d.toLocaleDateString(undefined, { day: 'numeric', month: 'short', year: 'numeric' });
}

export function title(c: Pick<Card, 'Title' | 'Year' | 'Season' | 'Kind'>): string {
  const base = c.Year ? `${c.Title} (${c.Year})` : c.Title;
  return c.Kind === 'season' && c.Season != null ? `${base} · Season ${c.Season}` : base;
}

/** "2 of 6 episodes done" and at most two states, the most common first. Never "missing". */
export function seasonLines(s: Summary | undefined): { count: string; states: string } | null {
  if (!s || !s.Total) return null;
  const states = s.States.filter(x => x.State !== 'missing').slice(0, 2).map(x => `${x.Count} ${x.State}`).join(' · ');
  return { count: `${s.Done} of ${s.Total} episode${s.Total === 1 ? '' : 's'} done`, states };
}

/** Short label under a poster. */
/** The note on the caller's own card in a library they cannot open (no library name). */
export function noAccessNote(c: Pick<Card, 'Step'>): string {
  return `This title ${c.Step === 'Ready' ? 'went' : 'goes'} into a library you don't have access to. Ask the admin for access.`;
}

export function posterLabel(c: Card): string {
  if (c.NoAccess) return 'No access';
  const problem = attentionLabel(c.Attention);
  if (problem) return problem;
  if (c.Step === 'Downloading') return `Downloading ${Math.floor(c.Progress * 100)} %`;
  const waiting = c.Step === 'WaitingForRelease' && !c.OnHold;
  const expected = waiting ? date(c.ExpectedRelease) : null;
  if (expected) return `${c.ExpectedReleaseKind ?? 'Expected'} ${expected}`;
  if (awaitsDigital(c)) return 'No digital date yet';
  return c.OnHold ? 'On hold' : stepLabel(c.Step);
}

/** "digital release 15 Jan 2027" for a film's home release date; null without a date or kind (series). */
export function releasePhrase(c: Pick<Card, 'ExpectedRelease' | 'ExpectedReleaseKind'>): string | null {
  const expected = date(c.ExpectedRelease);
  if (!expected || !c.ExpectedReleaseKind) return null;
  const kind = { Digital: 'digital', Physical: 'physical', Estimated: 'estimated digital' }[c.ExpectedReleaseKind];
  return kind ? `${kind} release ${expected}` : null;
}

/** The time note at the top right of a card. */
export function cardNote(c: Card, now = Date.now()): string | null {
  if ((notFound(c) || c.Step === 'Searching') && !notSearched(c)) return searchingFor(c.SearchingSince, now);
  if (c.Tab === 'Waiting') {
    if (c.OnHold) return 'on hold, not searching';
    const expected = date(c.ExpectedRelease);
    if (expected) return releasePhrase(c) ?? `expected ${expected}`;
    const retry = date(c.RetryAt);
    if (retry) return `next try ${retry}`;
    const cinema = date(c.CinemaRelease);
    if (!cinema || c.RetryAt) return null;
    return new Date(c.CinemaRelease as string).getTime() > now ? `in cinemas ${cinema}` : `in cinemas since ${cinema}`;
  }
  return timeNote(c);
}

/** Jellyfin ids come with or without dashes; cards in the DOM carry them without. */
export function normId(id: string): string {
  return id.replace(/-/g, '').toLowerCase();
}

/** What an episode row says: progress while downloading, the air date (or that there is none) while unaired. */
export function episodeState(e: Episode, now = Date.now()): string {
  if (e.State === 'downloading') return `downloading ${Math.floor(e.Progress * 100)} %`;
  if (e.State !== 'waiting') return e.State;
  const air = e.AirDate ? new Date(e.AirDate) : null;
  if (!air || Number.isNaN(air.getTime())) return 'air date not announced';
  return air.getTime() > now ? `airs ${date(e.AirDate ?? undefined)}` : 'waiting';
}

/** "next episode 18 Dec 2026" when a season still has unaired episodes with a date, else null. */
export function nextEpisode(eps: Episode[] | undefined, now = Date.now()): string | null {
  const next = (eps ?? []).filter(e => e.State === 'waiting' && e.AirDate && new Date(e.AirDate).getTime() > now)
    .map(e => e.AirDate as string).sort()[0];
  if (next) return `next episode ${date(next)}`;
  return (eps ?? []).some(e => e.State === 'waiting' && !e.AirDate) ? 'next air date not announced' : null;
}

/** The time of day, for "last scan 14:05". */
export function clock(iso: string | null | undefined): string | null {
  if (!iso) return null;
  const d = new Date(iso);
  return Number.isNaN(d.getTime()) ? null : d.toLocaleTimeString(undefined, { hour: '2-digit', minute: '2-digit' });
}

/** Admins: what the plugin does to bring an imported title into Jellyfin. */
export function scanLine(s: { Attempts: number; LastAt?: string | null; NextAt?: string | null; Problem?: string | null; Running: boolean } | null | undefined): string | null {
  if (!s) return null;
  if (s.Running) return 'Scanning its folder in Jellyfin now…';
  const next = clock(s.NextAt);
  const last = clock(s.LastAt);
  if (s.Attempts === 0) return s.Problem ? `Cannot scan: ${s.Problem}` : 'Scan planned.';
  const tries = s.Attempts === 1 ? '1 scan' : `${s.Attempts} scans`;
  const head = s.Problem ? `Last scan ${last ?? ''} failed: ${s.Problem}` : `Jellyfin scanned its folder (${tries}, last ${last ?? '?'}), not there yet.`;
  return next ? `${head} Next try ${next}.` : head;
}
