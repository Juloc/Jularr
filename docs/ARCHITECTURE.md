# Architektur

Ein ASP.NET-Host: `Jularr.Frontend` startet Razor Pages und API.
`Jularr.Backend` ist eine referenzierte .NET-Klassenbibliothek mit Services, Logic,
Data und PostgreSQL-Zugriff. Kein alter Web-Bereich, kein EF.

`Jularr.Integrations` bündelt externe Kommunikation als Klassenbibliothek.
`Logic/Plex` enthält den Plex-Client, `Data/Plex` seine Protokollantworten
und `Data/Common` gemeinsame Integrationsfehler. Backend-Services
entscheiden weiterhin über Anmeldung, Bibliotheksfreigabe und Registrierung.
Die bestehenden Host-Registrierungen bleiben unverändert. SMB-Freigaben
erreicht Jularr selbst oder Docker bindet sie als Volume ein, NFS immer als Volume;
dazu Synology API und per Docker Compose freigegebene Pfade. Konfiguration erfolgt über Services und Frontend.

Regeln: [AGENTS.md](../AGENTS.md); Bauen, Testen, Migrationen und Release: [Entwicklung](DEVELOPMENT.md).
Offene Arbeit steht in GitHub-Issues und PRs.


## Backend im gemeinsamen Host

Das Frontend braucht ProjectReferences auf `../Jularr.Backend/Jularr.Backend.csproj`
und `../Jularr.Workers/Jularr.Workers.csproj`.
Die Host-Anbindung ist in dessen `Program.cs` eingebaut.
Razor verwendet Services und deren Datenverträge; der Host
verwendet die vorgesehenen `Service/Core`-Adapter für Registrierung und Authentifizierung.
Datenbankkonfiguration, Connection und Transaction gehören vollständig ins Backend.

```csharp
using Jularr.Backend.Service.Core;
using Jularr.Workers;

builder.Services.AddJularrServices(builder.Configuration);
builder.Services.AddJularrWorkers();
```

`Jularr.Workers` enthält nur die Hintergrund-Worker (Scans, Download-Überwachung,
automatische Suche, Plex-Sync); sie rufen ausschließlich versionierte System-Services auf.

Das Backend liest `JULARR_DB` und bindet den Abschnitt `Authentication` selbst.
Die DI-Registrierung erstellt eine gemeinsame Datenquelle bei Bedarf und entsorgt
sie mit dem Host. SQL-Verbindungen werden erst beim notwendigen Datenzugriff geöffnet.
Services teilen innerhalb eines Aufrufs eine Connection und Transaction.
Logic, SQL, Runtime, Auth-Prüfer, Cache und Plex-Client sind intern; das Frontend
erhält die Services über DI. Die CLR-Feldmetadaten bleiben für Formulare verfügbar,
PostgreSQL-Typmetadaten bleiben im Backend.

Nach `Build()`: `app.UseExceptionHandler()` für den registrierten zentralen Handler,
`app.UseRouting()`, `app.UseRateLimiter()`, `app.UseAuthentication()` und
`app.UseAuthorization()`; dann `app.MapJularrServices()` neben `app.MapRazorPages()`.
Keine zweite Cookie-Registrierung. Backend ergänzt die vorhandene Cookie-Konfiguration
um DB-validierende Events und Secure/HttpOnly/SameSite. Sessions und persistente Cookies
gelten standardmäßig 30 Tage für alle Geräte. Bei Nutzung nach halber Laufzeit verlängert
das Backend zuerst die gültige DB-Session transaktional und danach das Cookie; normale
Seitenaufrufe schreiben nichts. Widerruf, Logout und abgelaufene Sessions bleiben endgültig.
Die unabhängige Cookie-Sliding-Expiration ist deaktiviert, damit Cookie und DB zusammen verlängert werden.

Data Protection verwendet den stabilen Anwendungskontext `Jularr`, unabhängig vom
Release-Verzeichnis. Die Schlüssel liegen in `DataPath/keys` (im Image `/data/keys`,
sonst im lokalen Anwendungsdatenordner), abweichend in `DataProtection:KeyDirectory`;
unter Windows schützt sie zusätzlich DPAPI. Unter Linux den Schlüsselordner
durch restriktive Dateirechte und gegebenenfalls Volume-Verschlüsselung schützen; das
Verzeichnis enthält vertrauliches Schlüsselmaterial. Schlüssel und DB müssen Updates überleben.
Cookies und Provider-Secrets aus dem bisherigen pfadabhängigen Schutzkontext müssen beim
einmaligen Wechsel neu ausgestellt beziehungsweise neu hinterlegt werden.
Keine Migration; nur eine leere Datenbank erhält beim Start die Baselines.

Razor ruft per DI dieselben Services direkt auf, beispielsweise
`await login.ExecuteAsync<LoginResultV1>(new LoginDataV1(email, password))`.
Nach erfolgreichem Auth-Aufruf übernimmt
`await ServiceApi.ApplyAuthenticationAsync(HttpContext, result, antiforgery)`
die Cookie-/Challenge-Effekte. Keine eigene Passwortprüfung und kein HTTP zum eigenen Backend.
Razor-POSTs brauchen weiterhin Antiforgery; die öffentliche Login-Seite sollte die
registrierte Rate-Limit-Policy `public` verwenden. API-Endpunkte deklarieren das selbst.

## Verfügbare Services

Alle öffentlichen Verträge liegen unter `Jularr.Backend.Data.<Area>.<Feature>.V1`,
Services entsprechend unter `Jularr.Backend.Service.<Area>.<Feature>.V1`.
Parameter erben von `BaseParameters`, Antworten von `BaseResponse`, Eingaben und
neutrale Logic-Daten von `BaseData`. Leere Parameter können bei direkten Aufrufen
entfallen; erforderliche Ressourcen-IDs bleiben ausdrücklich erforderlich.
SQL steht unmittelbar in `sql.Statement`; Logic teilt Connection und Transaction.

| Route | Verhalten |
| --- | --- |
| `GET /api/v1/auth` | Auth-Zustand, Plex-Flags und Antiforgery-Header |
| `POST /api/v1/auth/login` | E-Mail/Passwort, persistente DB-Session und geschütztes Cookie |
| `POST /api/v1/auth/register` | Deaktivierte Registrierungsanfrage mit eigenem Profile |
| `POST /api/v1/auth/plex` | Browsergebundener Plex-PIN-/JWT-Versuch und AuthorizationUrl |
| `POST /api/v1/auth/plex/{authChallengePublicId:guid}` | Bestätigung abfragen; Session oder Freigabeanfrage |
| `GET /api/v1/profiles` | Zugeordnete Profile seitenweise für die Auswahl lesen |
| `PUT /api/v1/auth/profile/{profileId:long}` | Ungepinntes Profile auswählen; Session-ID und Secret rotieren |
| `GET /api/v1/profiles/{profileId:long}` | Aktives, zugeordnetes Profile lesen |
| `PUT /api/v1/profiles/{profileId:long}` | DisplayName/UiLocaleId über den kanonischen Writer ändern |
| `GET /api/v1/sessions` | Eigene gültige Sessions seitenweise lesen |
| `DELETE /api/v1/sessions/{sessionPublicId:guid}` | Eigene Session widerrufen |
| `DELETE /api/v1/auth/session` | Aktuelle Session widerrufen und Browser abmelden |

API-Mutationen brauchen Cookie und `RequestVerificationToken` aus dem GET-Header.
Nach Login den erneuerten Header verwenden. Plex-Abfragen nicht häufiger als alle
fünf Sekunden senden. Ein Versuch läuft nach fünf Minuten ab und ist nur einmal abschließbar.
HTTP-Fehler und Feldvalidierung werden zentral als bereinigte ProblemDetails ausgegeben.
Session-/Plex-Geheimnisse erscheinen nicht im JSON; die DB speichert Session-Secret-Hashes.

Die zentrale Middleware prüft Session-Secret, Ablauf, Widerruf, CredentialRevision
und Account/Profile-Zuordnung. Schreibzugriffe prüfen und sperren den aktuellen
Zustand erneut in derselben Transaktion. `profile.self.update` verlangt Eigentum
im gemeinsamen Permission-Gate; im Profile-Service steht nur der Abgleich mit `Auth.ProfileId`.
Profile-PINs werden nicht durch automatische Auswahl umgangen: Login kann zunächst
eine Account-Session ohne aktives Profile erstellen.

Razor bindet Login, Plex, Profile-Auswahl, Session-Verwaltung, Logout und Profile-
Einstellungen direkt an diese Services. `ServiceError` klassifiziert erwartete
Fehler gemeinsam für API und Razor; `JularrPage` zeigt sie ohne Catch pro Seite.
Die verifizierte Profile-Sprache hat Vorrang vor Browser-Sprachhinweisen.
Admin-Routen verwenden Backend-Policies mit aktuellen DB-Rollenrechten.
MediaManager darf vorerst Medien manuell verwalten sowie Requests/Wanted bearbeiten.
Instanz-, Account-, Storage-, Provider- und Regelverwaltung bleiben Owner-only.
Rollenänderungen wirken auch mit bestehenden Cookies; Writes prüfen die Rolle erneut
unter derselben Session-Transaktion. Owner verwalten Accounts unter `/Admin/Accounts`
und UI-Beschreibungen/Übersetzungen unter `/Admin/Localization`; Settings verlinkt
die jeweils freigegebenen Bereiche. Medieninventar bleibt offen.

`/Admin/Instance` bietet Ownern Instanzname und Sprache über
`ReadInstanceSettingsV1` / `UpdateInstanceSettingsV1` mit Versionsprüfung.
Die API liegt unter `GET|PUT /api/v1/admin/instance/settings`; SQL und
Sprachvalidierung bleiben im Backend. Eine neue Installation benötigt hierfür
die frische [Instance-Baseline](../database/Instance.sql) nach der Account-Baseline.
Library, Requests und Playback sind schaltbar: Abschalten sperrt die jeweiligen Services
und entfernt ihre Links, ohne Daten zu löschen.
User `ReadInstanceCapabilitiesV1` liefert die verfügbaren Funktionen; Public
`ReadInstancePresentationV1` liefert ausschließlich Name und Sprachdefault.
Shell/Login verwenden den Namen, bei eigener Benennung mit „by Jularr“.
Die aktive Profilsprache hat Vorrang vor dem Instanzdefault; exakte Sprache,
Elternsprache und Englisch werden vom gemeinsamen Backend-Katalog aufgelöst.
Der Setup Wizard bündelt Owner und Sprache, Module, Bibliotheken sowie Quellen und Abschluss in vier Schritten.

`/Admin/Works` legt kanonische Works manuell an; `/Admin/Works/{id}` bearbeitet
den Titel mit Versionsprüfung und erhält weitere Titelquellen. `/Details/{id}`
und `/Favorites` (früher `/Watchlist`) lesen persistierte Medien und bearbeiten ausschließlich die
Favoriten und Sammlungen des aktiven Profils. `/Admin/Requests/Users` liest das vorhandene
Kontenverzeichnis; Quoten/Regelzuweisungen sind noch nicht implementiert.
Diese Grundlage benötigt zusätzlich die frische [Media-Baseline](../database/Media.sql).

`/Details/{id}` legt sprachbezogene Anfragen an; `/Requests` zeigt ausschließlich
Anfragen des aktiven Profils. `/Admin/Requests` bietet die Status-Tabs und
Freigabe/Ablehnung durch Owner/MediaManager. Freigabe verknüpft atomar einen
gemeinsamen Work-Target; `/Admin/Wanted` zeigt die gewünschten Sprachen und
pausiert/aktiviert diesen Bedarf. Wiederholte aktive Anfragen erzeugen keine
Dubletten. Paging bleibt eine begrenzte SELECT-Abfrage ohne Counts/HasMore.
Eine frische Installation benötigt dafür [Acquisition.sql](../database/Acquisition.sql)
nach Account und Media. Regeln/Quoten, einzelne Episoden/Editionen, Stornierung,
automatische Suche, Downloads und Import sind noch nicht verbunden.

Owner konfigurieren SMB/NFS unter `/Admin/Storage` und `/Setup/Storage` über
dieselben Services. Passwörter werden geschützt gespeichert; normale Seiten
kontaktieren das NAS nicht. Für Volumes zeigt die Seite die Zeilen für
`compose.yaml`, mit denen Docker die Freigabe einbindet; „Jetzt prüfen“
liest den Zustand, ausgefallene Freigaben prüft der Worker mit wachsender Pause erneut. Lokale Compose-Pfade sind nur aus
`Storage:LocalPaths` wählbar; Wake-on-LAN ist pro Verbindung als „nur Owner“ oder
„automatisch bei Abruf“ einstellbar. Library-Pfade liegen auf derselben Seite unter
der Verbindung und werden über einen sicheren Ordner-Browser gewählt. Scans laufen
im Hintergrund-Worker, automatisch nach dem in `/Admin/Instance` eingestellten Intervall (Standard 24 Stunden, 0 aus; schlafende NAS bleiben unberührt), `/Admin/Library` zeigt Inventar und Zuordnung, `/Admin/Activity` die Scans, die
Detailseite die gespeicherte Verfügbarkeit. Dafür sind die frischen
[Storage-](../database/Storage.sql) und [Library-Baselines](../database/Library.sql)
erforderlich; ffprobe analysiert die Streams, fpcalc mit einem AcoustID-Schlüssel erkennt Musik per Fingerabdruck.

Medienmodule/Profilsichtbarkeit, Metadatensprachregeln, Dateien/Cover, Monitoring,
Arr und Player sind damit noch nicht fertig. Bestehende Datenbanken werden nicht
automatisch erweitert; die lokale Vorschau bleibt separat.

`Service.Admin.Account.V1` bietet `ReadAccountsV1`, `ReadAccountV1` und
`UpdateAccountV1`: Name, Rolle und Aktivierung, mit Last-write-wins und Schutz des
letzten aktiven Owners. Rollen-/Statusänderungen widerrufen alte Sessions; Freigabe
verifiziert keine E-Mail. Parallele Account-Mutationen laufen serialisierbar und
melden einen bereinigten `concurrent_change`-Konflikt statt Daten zu überschreiben.
API: `GET /api/v1/admin/accounts`, `GET|PUT /api/v1/admin/accounts/{accountId:long}`.
`ReadAccountProfilesV1`, `AddAccountProfileV1` und `RemoveAccountProfileV1` verwalten
vorhandene Profile-Zuordnungen: `GET .../{accountId}/profiles`,
`POST|DELETE .../{accountId}/profiles/{profileId}`. Die Eigentümer-Zuordnung bleibt
erhalten; Entfernen widerruft betroffene Sessions atomar, ohne das Profile zu löschen.
`ReadAccountSessionsV1` und `RevokeAccountSessionV1` verwenden die bestehende Session-
Logic für `GET .../{accountId}/sessions` und `DELETE .../{accountId}/sessions/{sessionPublicId}`.
Auch der Owner erhält nur öffentliche Session-UUIDs, niemals Secrets oder interne IDs.

Listen liefern nur `Items`, `Page` und `PageSize`. Eine volle Seite bietet Weiter;
die folgende Seite darf leer sein. Keine zusätzlichen Paging- oder Zählabfragen.
Admin-Mutationen laden Listen nur beim Fehler erneut; Formulare und Buttons besitzen
gemeinsame Komponenten und Styles, keine nachgebauten Controls je Seite.

`/Admin/Providers` verwendet `ReadProvidersV1` und `UpdateProviderV1` zum Aktivieren
vorhandener Provider. API: `GET /api/v1/admin/providers`,
`PUT /api/v1/admin/providers/{providerId}`. Deaktiviertes Plex verschwindet aus dem
Anmeldeangebot.

