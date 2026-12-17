// Sample cards for test/e2e/browser/redesign.mjs: the accepted mockup's cards (mockups/downloads/data.js),
// copied and shaped like the plugin's /DownloadProgress/Items answer. Titles, people and releases are invented.
const day = 86400000;
const at = d => new Date(Date.now() + d * day).toISOString();
const eps = (n, fn) => Array.from({ length: n }, (_, i) => ({ Number: i + 1, Title: `Episode ${i + 1}`, ...fn(i + 1) }));
const sonarr = 'http://sonarr.example/series/';
const radarr = 'http://radarr.example/movie/';
const CLIENTS = { SABnzbd: 'http://sabnzbd.example/', qBittorrent: 'http://qbittorrent.example/' };

export function sampleItems() {
  const items = [
    // ---------- Active ----------
    {
      Key: 'movie:1', Kind: 'movie', Title: 'The Lighthouse Keeper', Year: 2024, Hue: 205,
      Tab: 'Active', Step: 'Downloading', Progress: 0.42, TotalBytes: 8.4e9, LeftBytes: 4.87e9, EtaSeconds: 1260,
      Mine: true, Requesters: ['Alex'], PlaceholderId: 'ph-lighthouse',
      Downloads: [{ Release: 'The.Lighthouse.Keeper.2024.1080p.WEB-DL', Client: 'SABnzbd', Indexer: 'Indexer A' }],
      ArrUrl: radarr + '1', ArrQueueUrl: 'http://radarr.example/activity/queue',
      Mock: 'New film, not in Jellyfin yet (only a placeholder)',
    },
    {
      Key: 'season:2:2', Kind: 'season', Title: 'Harbour Lights', Year: 2021, Season: 2, Hue: 150,
      Tab: 'Active', Step: 'Downloading', Progress: 0.63, TotalBytes: 14.2e9, LeftBytes: 5.2e9, EtaSeconds: 2400,
      Mine: true, Requesters: ['Alex', 'Sam'], LibraryItemId: 'series-harbour', PlaceholderId: 'ph-harbour-s2',
      Summary: { Done: 3, Total: 8, States: [{ State: 'downloading', Count: 2 }, { State: 'waiting', Count: 3 }] },
      Episodes: eps(8, n => n <= 3 ? { State: 'ready', Progress: 1 } : n <= 5 ? { State: 'downloading', Progress: n === 4 ? 0.71 : 0.22 }
        : { State: 'waiting', Progress: 0, AirDate: n === 8 ? null : at(n * 7 - 38) }),
      Downloads: [{ Release: 'Harbour.Lights.S02E04.1080p.WEB', Client: 'qBittorrent', Indexer: 'Indexer B' }],
      ArrUrl: sonarr + 'harbour-lights', ArrQueueUrl: 'http://sonarr.example/activity/queue',
      Mock: 'New season of a show already in Jellyfin',
    },
    {
      Key: 'movie:3', Mock: 'Unpacking, new film (placeholder only)', Kind: 'movie', Title: 'Copper Valley', Year: 2023, Hue: 30,
      Tab: 'Active', Step: 'Unpacking', Progress: 0.88, TotalBytes: 6.1e9, LeftBytes: 0, EtaSeconds: 180,
      Mine: false, Requesters: ['Sam'], PlaceholderId: 'ph-copper',
      Downloads: [{ Release: 'Copper.Valley.2023.2160p.WEB-DL', Client: 'SABnzbd', Indexer: 'Indexer A' }],
      ArrUrl: radarr + '3',
    },
    {
      Key: 'movie:4', Kind: 'movie', Title: 'Paper Planes Over Paris', Year: 2022, Hue: 330,
      Tab: 'Active', Step: 'WaitingForJellyfin', Progress: 1, TotalBytes: 4.3e9, LeftBytes: 0,
      Mine: false, Requesters: ['Robin'], PlaceholderId: 'ph-paper',
      Scan: { Attempts: 2, LastAt: at(-0.003), NextAt: at(0.0002), Running: false },
      ArrUrl: radarr + '4',
      Mock: 'Imported, Jellyfin has not picked it up yet',
    },
    {
      Key: 'movie:5', Mock: 'Download failed, new film', Kind: 'movie', Title: 'Silent Orchard', Year: 2020, Hue: 0,
      Tab: 'Active', Step: 'Downloading', Attention: 'DownloadFailed', Progress: 0.17, TotalBytes: 3.2e9, LeftBytes: 2.66e9,
      AttentionDetail: 'SABnzbd: Aborted, cannot be completed (missing articles)',
      Mine: true, Requesters: ['Alex'],
      Downloads: [{ Release: 'Silent.Orchard.2020.1080p.BluRay', Client: 'SABnzbd', Indexer: 'Indexer C' }],
      ArrUrl: radarr + '5', ArrQueueUrl: 'http://radarr.example/activity/queue',
    },
    {
      Key: 'movie:6', Mock: 'Import blocked, added in Radarr only', Kind: 'movie', Title: 'The Glass Coast', Year: 2019, Hue: 260,
      Tab: 'Active', Step: 'Importing', Attention: 'ImportBlocked', Progress: 1, TotalBytes: 5.5e9, LeftBytes: 0,
      AttentionDetail: 'One or more movies expected in this release were not imported or missing · Sample',
      Mine: false, ArrOnly: true,
      Downloads: [{ Release: 'The.Glass.Coast.2019.720p.WEB', Client: 'qBittorrent', Indexer: 'Indexer B' }],
      ArrUrl: radarr + '6', ArrQueueUrl: 'http://radarr.example/activity/queue',
    },
    {
      Key: 'season:7:1', Mock: 'Paused, new show', Kind: 'season', Title: 'Moonfield Station', Year: 2025, Season: 1, Hue: 185,
      Tab: 'Active', Step: 'Paused', Progress: 0.3, TotalBytes: 9.6e9, LeftBytes: 6.7e9,
      Mine: false, Requesters: ['Robin'], PlaceholderId: 'ph-moonfield',
      Summary: { Done: 0, Total: 6, States: [{ State: 'paused', Count: 6 }] },
      Episodes: eps(6, () => ({ State: 'paused', Progress: 0.3 })),
      Downloads: [{ Release: 'Moonfield.Station.S01.1080p.WEB', Client: 'qBittorrent', Indexer: 'Indexer B' }],
      ArrUrl: sonarr + 'moonfield-station', ArrQueueUrl: 'http://sonarr.example/activity/queue',
    },

    {
      Key: 'movie:8', Kind: 'movie', Title: 'Northbound Letters', Year: 2024, Hue: 120, Mock: 'Importing, new film (placeholder only)',
      Tab: 'Active', Step: 'Importing', Progress: 1, TotalBytes: 2.9e9, LeftBytes: 0,
      Mine: true, Requesters: ['Alex'], PlaceholderId: 'ph-northbound',
      Downloads: [{ Release: 'Northbound.Letters.2024.1080p.WEB-DL', Client: 'SABnzbd', Indexer: 'Indexer A' }],
      ArrUrl: radarr + '8',
    },

    {
      Key: 'movie:9', Kind: 'movie', Title: 'Lanterns at Low Tide', Year: 2021, Hue: 45, Mock: 'Downloading, stalled: risky buttons visible',
      Tab: 'Active', Step: 'Downloading', Stalled: true, Progress: 0.58, TotalBytes: 5.2e9, LeftBytes: 2.2e9,
      Mine: false, Requesters: ['Sam'],
      Downloads: [{ Release: 'Lanterns.at.Low.Tide.2021.1080p.WEB', Client: 'qBittorrent', Indexer: 'Indexer B' }],
      ArrUrl: radarr + '9', ArrQueueUrl: 'http://radarr.example/activity/queue',
    },

    // ---------- Requested ----------
    {
      Key: 'movie:10', Mock: 'Waiting for approval, film: one Radarr target, plain confirm', Kind: 'movie', Title: 'Winter Atlas', Year: 2026, Hue: 210,
      Tab: 'Requested', Step: 'PendingApproval', Progress: 0, TotalBytes: 0, LeftBytes: 0,
      Mine: false, Requesters: ['Sam'],
    },
    {
      Key: 'season:11:3', Mock: 'Waiting for approval, show: two Sonarr targets, folder choice', Kind: 'season', Title: 'Little Fox Rangers', Year: 2018, Season: 3, Hue: 40,
      Tab: 'Requested', Step: 'PendingApproval', Progress: 0, TotalBytes: 0, LeftBytes: 0,
      Mine: true, Requesters: ['Alex'], LibraryItemId: 'series-foxes',
    },
    {
      Key: 'movie:12', Mock: 'Searching, new film', Kind: 'movie', Title: 'Ember and Ash', Year: 2025, Hue: 15,
      Tab: 'Active', Step: 'Searching', Progress: 0, TotalBytes: 0, LeftBytes: 0, SearchingSince: at(-2),
      Mine: true, Requesters: ['Alex'], ArrUrl: radarr + '12',
    },
    {
      Key: 'movie:13', Kind: 'movie', Title: 'The Quiet Engineers', Year: 2017, Hue: 100,
      Tab: 'Requested', Step: 'Searching', Attention: 'NotMonitored', Progress: 0, TotalBytes: 0, LeftBytes: 0,
      Mine: false, Requesters: ['Robin'], LibraryItemId: 'film-engineers', ArrUrl: radarr + '13',
      Mock: 'In Radarr, not monitored (film already in Jellyfin): no buttons, only the Radarr pill',
    },
    {
      Key: 'movie:15', Kind: 'movie', Title: 'Cedar Street Choir', Year: 2016, Hue: 330,
      Tab: 'Requested', Step: 'Searching', Attention: 'NotInArr', Progress: 0, TotalBytes: 0, LeftBytes: 0,
      Mine: false, Requesters: ['Sam'], Mock: 'Only in Seerr: not in Radarr, not in Jellyfin',
    },
    {
      Key: 'season:16:1', Kind: 'season', Title: 'Tidewater', Year: 2022, Season: 1, Hue: 175,
      Tab: 'Requested', Step: 'Searching', Attention: 'NotMonitored', Progress: 0, TotalBytes: 0, LeftBytes: 0,
      Mine: true, Requesters: ['Alex'], ArrUrl: sonarr + 'tidewater', Mock: 'In Sonarr, season not monitored: no buttons, only the Sonarr pill',
    },
    {
      Key: 'season:17:2', Kind: 'season', Title: 'Salt Road', Year: 2020, Season: 2, Hue: 20,
      Tab: 'Requested', Step: 'Searching', Attention: 'Missing', HasFiles: true, Progress: 0, TotalBytes: 0, LeftBytes: 0,
      Mine: false, Requesters: ['Robin'], LibraryItemId: 'series-saltroad', ArrUrl: sonarr + 'salt-road',
      Mock: 'In Sonarr, monitored but missing: Search; Remove request fails (episodes already downloaded)',
    },

    {
      Key: 'season:14:1', Kind: 'season', Title: 'Sky Blade Academy', Year: 2026, Season: 1, Hue: 300, Anime: true, Mock: 'Waiting for approval, anime: suggests the anime folder',
      Tab: 'Requested', Step: 'PendingApproval', Progress: 0, TotalBytes: 0, LeftBytes: 0,
      Mine: false, Requesters: ['Robin'],
    },

    // ---------- Not found (on Active, after 30 days without a release) ----------
    {
      Key: 'movie:20', Mock: 'Not found for 47 days', Kind: 'movie', Title: 'A Map of Small Islands', Year: 1998, Hue: 190,
      Tab: 'Active', Step: 'Searching', Attention: 'NoReleaseFound', Progress: 0, TotalBytes: 0, LeftBytes: 0,
      SearchingSince: at(-47), Mine: true, Requesters: ['Alex'], ArrUrl: radarr + '20',
    },

    // ---------- Waiting ----------
    {
      Key: 'movie:30', Mock: 'Not released yet (placeholder only)', Kind: 'movie', Title: 'Starlight Ferry', Year: 2027, Hue: 280,
      Tab: 'Waiting', Step: 'WaitingForRelease', Progress: 0, TotalBytes: 0, LeftBytes: 0,
      ExpectedRelease: at(64), ExpectedReleaseKind: 'Digital', Mine: false, Requesters: ['Sam'], PlaceholderId: 'ph-starlight', ArrUrl: radarr + '30',
    },
    {
      Key: 'season:31:4', Mock: 'On hold, show already in Jellyfin', Kind: 'season', Title: 'Harbour Lights', Year: 2021, Season: 4, Hue: 150,
      Tab: 'Waiting', Step: 'WaitingForRelease', OnHold: true, Progress: 0, TotalBytes: 0, LeftBytes: 0,
      Mine: true, Requesters: ['Alex'], LibraryItemId: 'series-harbour', ArrUrl: sonarr + 'harbour-lights',
    },

    {
      Key: 'movie:32', Mock: 'Release in 9 days', Kind: 'movie', Title: 'Orchid Station', Year: 2026, Hue: 320,
      Tab: 'Waiting', Step: 'WaitingForRelease', Progress: 0, TotalBytes: 0, LeftBytes: 0,
      ExpectedRelease: at(9), ExpectedReleaseKind: 'Physical', Mine: true, Requesters: ['Alex'], ArrUrl: radarr + '32',
    },
    {
      Key: 'season:33:2', Mock: 'Season 2 airs in 23 days, show in Jellyfin', Kind: 'season', Title: 'Brass Meridian', Year: 2024, Season: 2, Hue: 30,
      Tab: 'Waiting', Step: 'WaitingForRelease', Progress: 0, TotalBytes: 0, LeftBytes: 0,
      ExpectedRelease: at(23), Mine: false, Requesters: ['Robin'], LibraryItemId: 'series-brass', ArrUrl: sonarr + 'brass-meridian',
    },
    {
      Key: 'movie:34', Mock: 'Release in half a year', Kind: 'movie', Title: 'Nightjar Road', Year: 2027, Hue: 250,
      Tab: 'Waiting', Step: 'WaitingForRelease', Progress: 0, TotalBytes: 0, LeftBytes: 0,
      ExpectedRelease: at(180), ExpectedReleaseKind: 'Estimated', Mine: false, Requesters: ['Sam'], ArrUrl: radarr + '34',
    },
    {
      Key: 'movie:35', Mock: 'No release date, next try in 14 days', Kind: 'movie', Title: 'Kites over Kiln', Year: 2019, Hue: 80,
      Tab: 'Waiting', Step: 'WaitingForRelease', Progress: 0, TotalBytes: 0, LeftBytes: 0,
      RetryAt: at(14), Mine: true, Requesters: ['Alex'], ArrUrl: radarr + '35',
    },
    {
      Key: 'movie:36', Mock: 'In cinemas in 40 days, no home release date yet', Kind: 'movie', Title: 'Salt and Starlings', Year: 2027, Hue: 210,
      Tab: 'Waiting', Step: 'WaitingForRelease', Progress: 0, TotalBytes: 0, LeftBytes: 0,
      CinemaRelease: at(40), Mine: false, Requesters: ['Robin'], ArrUrl: radarr + '36',
    },

    // ---------- Ready ----------
    {
      Key: 'movie:40', Mock: 'Ready film', Kind: 'movie', Title: 'The Last Tram Home', Year: 2023, Hue: 55,
      Tab: 'Ready', Step: 'Ready', Progress: 1, TotalBytes: 7.1e9, LeftBytes: 0, ReadyAt: at(-0.2),
      ItemId: 'film-tram', Mine: true, Requesters: ['Alex'], ArrUrl: radarr + '40',
    },
    {
      Key: 'season:41:1', Mock: 'Ready season', Kind: 'season', Title: 'Jake and the Lagoon Pirates', Year: 2011, Season: 1, Hue: 170,
      Tab: 'Ready', Step: 'Ready', Progress: 1, TotalBytes: 11e9, LeftBytes: 0, ReadyAt: at(-0.5),
      ItemId: 'season-lagoon-1', LibraryItemId: 'series-lagoon', Mine: false, Requesters: ['Sam'], ArrUrl: sonarr + 'lagoon-pirates',
      Summary: { Done: 10, Total: 10, States: [{ State: 'ready', Count: 10 }] },
      Episodes: eps(10, () => ({ State: 'ready', Progress: 1 })),
    },
  ];
  return items.map(({ Mock, Hue, PlaceholderId, HasFiles, Anime, ...c }) => {
    const notSearched = ['NotInArr', 'NotMonitored', 'Missing'].includes(c.Attention);
    const client = c.Downloads?.[0]?.Client;
    return {
      SlowUpdates: false, Stalled: false, ArrOnly: false, ...c,
      // the server's tab rule: searching titles (also not found) on Active, "not searching" on Requested
      Tab: notSearched ? 'Requested' : c.Tab,
      ClientName: client ?? null,
      ClientUrl: client ? CLIENTS[client] : null,
      Case: Mock,
    };
  });
}
