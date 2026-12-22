-- VPN per source, second part (see 0077): the acquisition connections and the source browser.
ALTER TABLE "AcquisitionConnections" ADD COLUMN "UseVpn" boolean NOT NULL DEFAULT FALSE;
ALTER TABLE "AcquisitionConnections" ADD CONSTRAINT "AcquisitionConnections_UseVpn_check"
    CHECK (NOT "UseVpn" OR "AcquisitionConnectionTypeId" NOT IN (2, 9));

-- The source browser's own switch (an instance setting; base's settings store is not used by Jularr's backend).
ALTER TABLE "InstanceSettings" ADD COLUMN "BrowserUseVpn" boolean NOT NULL DEFAULT FALSE;
