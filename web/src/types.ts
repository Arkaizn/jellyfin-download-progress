export interface Summary { Done: number; Total: number; States: { State: string; Count: number }[] }
export interface Episode { Number: number; Title?: string; State: string; Progress: number; AirDate?: string | null }
export interface Download { Release?: string; Indexer?: string; Client?: string; Protocol?: string }
/** Admins: where scanning an imported title's folder in Jellyfin stands. */
export interface Scan { Attempts: number; LastAt?: string | null; NextAt?: string | null; Folder?: string | null; Problem?: string | null; Running: boolean }
export interface Card {
  Key: string;
  Kind: 'movie' | 'season';
  Title: string;
  Year?: number;
  Season?: number;
  PosterUrl?: string;
  ItemId?: string;
  /** The caller's own request went into a library they cannot open: no Jellyfin ids, a note instead. */
  NoAccess?: boolean;
  /** The film or series already in Jellyfin (any card); poster, title and the Jellyfin pill link to it. */
  LibraryItemId?: string | null;
  Scan?: Scan | null;
  BarItemIds?: string[];
  Tab: 'Active' | 'Requested' | 'Waiting' | 'Ready';
  Step: string;
  Attention?: string;
  AttentionDetail?: string;
  Progress: number;
  TotalBytes: number;
  LeftBytes: number;
  EtaSeconds?: number;
  SlowUpdates: boolean;
  Stalled: boolean;
  /** The downloaded bytes have not grown for 30 minutes. */
  NoProgress?: boolean;
  Mine: boolean;
  ArrOnly: boolean;
  Requesters?: string[];
  Summary?: Summary;
  Episodes?: Episode[];
  ExpectedRelease?: string;
  /** Films only: which home release ExpectedRelease is; absent for series and undated cards. */
  ExpectedReleaseKind?: 'Digital' | 'Physical' | 'Estimated';
  /** Films only: the cinema date (past or future), while the film is not out at home yet. */
  CinemaRelease?: string;
  OnHold?: boolean;
  RetryAt?: string;
  SearchingSince?: string;
  ArrUrl?: string;
  ArrQueueUrl?: string;
  ReadyAt?: string;
  Downloads?: Download[];
  /** Admins: the download client's name and web address, while a download exists. */
  ClientName?: string | null;
  ClientUrl?: string | null;
}
export interface ItemsResponse { Version: number; IsAdmin: boolean; Unavailable: string[]; RowShowsNotSearched?: boolean; RowHidden?: string[]; CalendarUrl?: string | null; Items: Card[] }
export interface CountResponse { Active: number; Mine: number; Version: number }
export interface ActionResult { Ok: boolean; Message: string }
/** A root folder Approve / "Add to" can download into. */
export interface TargetFolder { Name: string; Path: string; Profile: string; ProfileId: number; Suggested: boolean }
/** A quality profile of that Radarr/Sonarr server. */
export interface TargetProfile { Id: number; Name: string }
export interface TargetsResponse { Folders: TargetFolder[]; Profiles: TargetProfile[] }
/** A Jellyfin library and, while it scans, how far. */
export interface LibraryScan {
  Id: string; Name: string; Scanning: boolean; Percent?: number | null; Since?: string | null;
  /** Started on the Downloads page and still waiting or running: only then can it be aborted. */
  CanAbort?: boolean;
  /** Waits for the scans started before it. */
  Queued?: boolean;
  /** Told to stop, not stopped yet. */
  Aborting?: boolean;
  /** Not scanning, and its last scan from the Downloads page was aborted. */
  Aborted?: boolean;
  /** Scanned by Jellyfin's own scan of all libraries, which only stops as a whole. */
  FullScan?: boolean;
}
