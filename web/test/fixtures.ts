import type { Card, ItemsResponse } from '../src/types';

export function card(over: Partial<Card> = {}): Card {
  return {
    Key: 'movie:1', Kind: 'movie', Title: 'Tears of Steel', Year: 2012, Tab: 'Active', Step: 'Downloading',
    Progress: 0.42, TotalBytes: 4.8 * 1024 ** 3, LeftBytes: 2.8 * 1024 ** 3, EtaSeconds: 360, SlowUpdates: false,
    Stalled: false, Mine: true, ArrOnly: false, BarItemIds: ['11111111-2222-3333-4444-555555555555'], ...over,
  };
}

export function state(items: Card[], isAdmin = false): ItemsResponse {
  return { Version: 1, IsAdmin: isAdmin, Unavailable: [], Items: items };
}
