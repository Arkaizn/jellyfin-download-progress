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
  /** The film or series already in Jellyfin, for a title nothing searches for. */
  LibraryItemId?: string | null;
  Scan?: Scan | null;
  BarItemIds?: string[];
  Tab: 'Active' | 'Requested' | 'NotFound' | 'Waiting' | 'Ready';
  Step: string;
  Attention?: string;
  AttentionDetail?: string;
  Progress: number;
  TotalBytes: number;
  LeftBytes: number;
  EtaSeconds?: number;
  SlowUpdates: boolean;
  Stalled: boolean;
  Mine: boolean;
  ArrOnly: boolean;
  Requesters?: string[];
  Summary?: Summary;
  Episodes?: Episode[];
  ExpectedRelease?: string;
  OnHold?: boolean;
  RetryAt?: string;
  SearchingSince?: string;
  ArrUrl?: string;
  ArrQueueUrl?: string;
  ReadyAt?: string;
  Downloads?: Download[];
}
export interface ItemsResponse { Version: number; IsAdmin: boolean; Unavailable: string[]; RowShowsNotSearched?: boolean; RowHidden?: string[]; Items: Card[] }
export interface CountResponse { Active: number; Mine: number; Version: number }
export interface ActionResult { Ok: boolean; Message: string }
