-- Stage 1.2 of the move onto base: which base person is which Jularr account. Written only by the people import of Jularr.Web
-- (JULARR_IMPORT_PEOPLE). No foreign key into schema "base": base's tables belong to base. Nothing old is changed.
CREATE TABLE "AccountBaseUsers" (
    "AccountId" bigint NOT NULL,
    "BaseUserId" uuid NOT NULL,
    "ImportedAt" timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT "PK_AccountBaseUsers" PRIMARY KEY ("AccountId"),
    CONSTRAINT "UX_AccountBaseUsers_BaseUserId" UNIQUE ("BaseUserId"),
    CONSTRAINT "FK_AccountBaseUsers_Accounts" FOREIGN KEY ("AccountId") REFERENCES "Accounts" ("Id") ON DELETE CASCADE
);
