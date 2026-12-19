-- VPN per source (owner's decision of 2026-12-19): each source chooses itself whether Jularr reaches it through a VPN tunnel. Nothing changes for an
-- existing source (the default is direct); the torrent engine is always VPN and has no switch. SABnzbd and qBittorrent, and Plex, Jellyfin and Emby, are
-- only ever called on the LAN, so they can never be switched to VPN (the list lives once in code: Logic/Network/NetworkSources, matched by a test).
ALTER TABLE "AcquisitionConnections" ADD COLUMN "UseVpn" boolean NOT NULL DEFAULT FALSE;
ALTER TABLE "AcquisitionConnections" ADD CONSTRAINT "AcquisitionConnections_UseVpn_check"
    CHECK (NOT "UseVpn" OR "AcquisitionConnectionTypeId" NOT IN (2, 9));

ALTER TABLE "Providers" ADD COLUMN "UseVpn" boolean NOT NULL DEFAULT FALSE;
ALTER TABLE "Providers" ADD CONSTRAINT "Providers_UseVpn_check"
    CHECK (NOT "UseVpn" OR "Key" NOT IN ('plex', 'jellyfin', 'emby'));

-- The source browser's own switch (an instance setting; base's settings store is not used by Jularr's backend).
ALTER TABLE "InstanceSettings" ADD COLUMN "BrowserUseVpn" boolean NOT NULL DEFAULT FALSE;
