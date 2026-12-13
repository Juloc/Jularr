# Jularr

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

Regeln: [AGENTS.md](AGENTS.md); Bauen, Testen, Migrationen und Release: [Entwicklung](docs/DEVELOPMENT.md).
Offene Arbeit steht in GitHub-Issues und PRs.

## Reader und Vorlesen

Der Reader nutzt standardmäßig Gerätestimmen. Optionale neuronale Stimmen laufen
lokal im Browser: Der Owner aktiviert ein Modell in der Modulverwaltung; auf dem
Gerät wird es ausdrücklich installiert, die Stimmwahl im Profil gespeichert.
Keine automatische Modellinstallation und keine serverseitige Sprachsynthese.
[Lizenzumfang des Browser-Clients](src/Jularr.Frontend/BROWSER-LICENSE.md).

### Optionale TranslateGemma-Übersetzung

Der Server übersetzt mit TranslateGemma in einem **separat bereitgestellten, privaten Ollama-Dienst**.
Mozillas Browser-Übersetzung (Bergamot) ist nur noch ein Notfall: das Modul „Buchseiten im Browser
mit Mozilla übersetzen“ (Modulverwaltung, standardmäßig aus) springt ein, wenn der Server eine Seite nicht übersetzen kann.
Dessen Modellgewichte und Modell-Laufzeit sind **nicht** Teil des Jularr-Images.
In `.env` kann `JULARR_OLLAMA_ENDPOINT=http://ollama:11434` gesetzt werden, wenn
der Dienst unter diesem Namen aus dem Jularr-Container erreichbar ist. Der
Ollama-Port darf nicht öffentlich freigegeben sein. Nach Neustart des Jularr-Dienstes:
`/Admin/Instance/Translation` öffnen, Speicherbedarf des persistenten Ollama-Volumes
prüfen und die dort wirklich freien Bytes im Feld „Freier Platz des Ollama-Modellvolumes“ eintragen
(`JULARR_OLLAMA_VERIFIED_FREE_BYTES` bleibt als Rückfall; Null sperrt jeden Download; mindestens 2 GB Reserve). Download in der Modellansicht ausdrücklich auslösen; der Vorgang läuft
im begrenzten Host-Worker weiter und der Status ist durch Aktualisieren sichtbar.
Nach einer Jularr-Unterbrechung kann ein angehaltener Pull erneut gestartet werden;
dies ist noch keine dauerhafte Job-Historie. Anschließend den kurzen Benchmark ausführen.

Zusätzliche lokale Übersetzungen werden im Reader blockweise separat gespeichert;
Bergamot-Übersetzungen werden nicht überschrieben. Generierung über den Server ist
vorerst nur für Owner freigegeben; ein echter Modellserver und die Hardwarequalität
müssen vor produktiver Verwendung geprüft werden. **Der Benchmark ist nur ein
Geschwindigkeits-/Smoke-Test**, keine Prüfung literarischer Genauigkeit. Automatische
Runtime-Installation, dauerhafte Downloadfortschrittsanzeige und erweiterte
Glossar-/QA-Regeln bleiben unter [#881](https://github.com/Juloc/Jularr/issues/881)
und [#985](https://github.com/Juloc/Jularr/issues/985) geplant.

## Docker Compose

[compose.yaml](compose.yaml) braucht nur Image, Port und Volumes; `.env.example` nach `.env`
kopieren, Release und Datenbankpasswort setzen, `docker compose up -d`, dann `http://<host>:8097`
öffnen und den Owner anlegen. Jede Funktion arbeitet ohne weitere Einstellungen: Das
[Image](Dockerfile) bringt Jellyfins FFmpeg (Hardware-Transcoding für Intel, AMD und NVIDIA), das statische fpcalc von Chromaprint, 7-Zip, par2, DjVuLibre (ddjvu und djvused für DjVu-Bücher) und den PostgreSQL-18-Client mit
(auf dem `PATH` gefunden; ein gesetzter Pfad gewinnt, ein leerer schaltet das Programm ab), aller
Zustand liegt unter `DataPath` (`/data` im Image: `keys`, `backups`, `trickplay`, `translation`, `ocr`),
Bibliotheken unter `/media` (`Storage:LocalPaths`). Eine leere Datenbank erhält beim ersten Start
die Baselines mit den nummerierten Migrationen; eine ältere bestehende Version wird nur nach
erfolgreichem Backup migriert.

### Browser für Quellen mit Browserprüfung

Anna-Suchen unterscheiden bestätigte Nulltreffer von unlesbaren Seiten, Browserprüfungen,
Rate-Limits und Zeitüberschreitungen. Erfolgreiche Seiten werden nur innerhalb eines
Suchlaufs wiederverwendet. Zuletzt erfolgreiche vertrauenswürdige Mirrors werden bevorzugt;
unlesbare Mirrors pausieren fünf Minuten, andere Verbindungsfehler eine Minute.
Ein Direkt-Download (Anna, OPDS), der mittendrin abbricht, setzt nach einer Minute an der gespeicherten Stelle fort (`Range`/`If-Range`),
wenn die Quelle per ETag oder Last-Modified belegt, dass die Datei dieselbe ist; sonst beginnt er neu.

Bei der Buchauswahl gelten erkennbare Zusammenfassungen, Kurzfassungen, Workbooks
und Guides zum angefragten Original als anderes Werk. Autorname oder eine Suche
nach einer ISBN heben diesen Titelkonflikt nicht auf. Ausdrücklich angefragte
Zusammenfassungen und Guides bleiben über ihren eigenen Titel oder Alias zulässig.

**Standardmäßig deaktiviert.** Das optionale Modul **Browser** lässt sich im Adminbereich
unter `/Admin/Instance/Modules` einschalten und wieder ausschalten; es hängt von
**Acquisition** ab. Jularr benötigt dafür keinen zweiten Container, keine Root-Befehle
aus dem Webprozess und keinen öffentlich erreichbaren Debugging-Port.

Auf `/Admin/Browser` lässt sich der Browser mit **Installieren** direkt aktivieren,
ohne `.env`-Eintrag oder zusätzlichen Compose-Dienst. **Aktualisieren** prüft Googles
offiziellen Chrome-for-Testing-Stable-Kanal auf eine neuere Version, **Reparieren**
installiert das Paket erneut; **Deinstallieren** deaktiviert das Modul und entfernt
die verwalteten Dateien. Diese Aktionen werden durch den bestehenden Worker ausgeführt,
nicht durch Shell- oder Root-Befehle des Webprozesses.

Beim Einschalten lädt Jularr die aktuelle Stable-Version von Chrome for Testing
für Linux x64 oder arm64 nach `DataPath/browser/managed`. Die Versionsmetadaten
und das Paket stammen von festgelegten offiziellen HTTPS-Adressen; bei einem Update
wird die bisherige Installation bis zur geprüften Bereitstellung behalten.
Download und Entpacken haben Größen- und Pfadgrenzen.
Vor jedem Start leert Jularr die Caches im Profil des Browsers (höchstens 100 MB, solange er läuft);
Cookies und Local Storage bleiben, damit eine Quelle ihre Sitzung behält.
Der Hintergrunddienst aktiviert Chrome nach der Installation automatisch. Ein Neustart
oder eine Container-Neuerstellung behält den Browser unter dem persistenten `/data`.
Der Installationsfortschritt und Fehler erscheinen unter `/Admin/Browser`; die
Modulverwaltung prüft den Zustand ungefähr alle 30 Sekunden.

Das Image enthält die benötigten Chrome-Laufzeitbibliotheken, einschließlich der
`t64`-Paketnamen neuerer Ubuntu-Versionen, und den virtuellen Bildschirm Xvfb. Die Image-CI prüft den verwalteten
Chrome-Versionsstand als unprivilegierter Anwendungsbenutzer.

Ohne eigenen Bildschirm (`DISPLAY`) startet Jularr unter Linux einen eigenen Xvfb
(1280×900, 24 Bit) und darauf Chrome als normales Fenster, nicht headless, mit WebGL über
SwiftShader statt Grafikkarte; Xvfb endet
mit dem Browser, Reste nach einem Absturz räumt der nächste Start weg. Fehlt Xvfb oder
startet er nicht, läuft Chrome wie bisher headless und das Ereignisprotokoll nennt den
Grund. `/Admin/Browser` zeigt, ob der Browser „mit virtuellem Bildschirm“ oder
„unsichtbar (headless)“ läuft.

Beim Ausschalten wird die Browserbenutzung unterbunden und der eigene Prozess gestoppt.
Jularr entfernt nur seine verwalteten Browserdateien, temporären Dateien, Cookies und
sein Browserprofil; Bibliotheken, NAS-Mounts und andere Downloadordner bleiben erhalten.
Ein vorhandener manuell konfigurierter Browser über `Browser:Path` oder
`Browser:RemoteAddress` bleibt als Konfigurationsoption erhalten.

Bei einer manuellen Prüfung von Anna’s Archive öffnet „Browser bedienen“ unter
`/Admin/Browser` oben eine bedienbare Ansicht derselben lokalen Chrome-Sitzung. Die
Quellenauswahl und der Öffnen-Knopf stehen vor den Diagnoseabschnitten. Zugriff
haben Owner mit `acquisition.manage`; Bild und Eingaben sind an
die öffnende Anmeldesitzung gebunden. Solange diese Ansicht aktiv ist, wechselt die
Automatik die Seite nicht. Nach zwei Minuten ohne Abruf oder Eingabe wird die
Bedienfreigabe frei; die öffnende Sitzung behält einen direkten Wiederverbinden-Knopf.
Kurze Bildabruf-Fehler werden begrenzt erneut versucht; das letzte Bild bleibt dabei
sichtbar und Eingaben sind bis zur Wiederverbindung gesperrt. Wiederöffnen erhält
die aktuelle Seite derselben Quelle. Die automatische Suche nutzt ebenfalls diesen
Haupt-Tab und schließt nur ihre zusätzlichen Alternativ-Tabs.
„Fertig und schließen“ und normales Stoppen erhalten das Profil; nur Zurücksetzen
oder Ausschalten des verwalteten Browser-Moduls löschen es. Die Ansicht überträgt
keine beliebigen Debugging-Befehle und erlaubt keine direkten Browser-Downloads.
Ein zusätzlicher Container oder öffentliches Debugging-Port ist dafür nicht nötig.

**Sicherheit:** Die normale HTTPS-Adressprüfung ist keine vollständige Browser-
Netzwerkisolierung. Für nicht vertrauenswürdige Seiten muss die ausgehende
Verbindungsbegrenzung gegen interne IPs auch für Redirects, Skripte, Frames und
nachgeladene Ressourcen noch in einer isolierten Debian-Docker-Umgebung nachgewiesen
werden ([#1483](https://github.com/Juloc/Jularr/issues/1483)). Der optionale Browser
darf vor diesem Test nicht als sicherer Produktivpfad freigegeben werden. Für Prüfungen,
die eine Person lösen muss, zeigt Jularr weiterhin den manuellen Link; es gibt keinen
CAPTCHA-Bypass.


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
die frische [Instance-Baseline](database/Instance.sql) nach der Account-Baseline.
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
Diese Grundlage benötigt zusätzlich die frische [Media-Baseline](database/Media.sql).

`/Details/{id}` legt sprachbezogene Anfragen an; `/Requests` zeigt ausschließlich
Anfragen des aktiven Profils. `/Admin/Requests` bietet die Status-Tabs und
Freigabe/Ablehnung durch Owner/MediaManager. Freigabe verknüpft atomar einen
gemeinsamen Work-Target; `/Admin/Wanted` zeigt die gewünschten Sprachen und
pausiert/aktiviert diesen Bedarf. Wiederholte aktive Anfragen erzeugen keine
Dubletten. Paging bleibt eine begrenzte SELECT-Abfrage ohne Counts/HasMore.
Eine frische Installation benötigt dafür [Acquisition.sql](database/Acquisition.sql)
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
[Storage-](database/Storage.sql) und [Library-Baselines](database/Library.sql)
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

## Plex-Anmeldung

Plex-Anmeldung und -Registrierung stellt der Owner unter `/Admin/Providers` beim verbundenen
Plex-Server ein (`ReadPlexSignInV1`, `UpdatePlexSignInV1`; standardmäßig aus): Anmeldung,
Registrierung, Freigabe neuer Konten (standardmäßig an) und die Bibliotheken, deren Nutzer sich
registrieren dürfen (keine gewählt: jede). Die Bibliotheken zeigt die Seite aus der Liste, die der Server zuletzt geliefert hat (Test, Sync oder Gesundheitsprüfung); beim Öffnen fragt sie den Server nicht. Neue Plex-Konten starten in der Instanzsprache.
`Authentication:SessionLifetimeHours` bleibt 720 (30 Tage), zulässig 1–720.

Plex-Neuregistrierung braucht eine bestätigte E-Mail und Zugriff auf eine dieser Libraries
des verbundenen Servers mit dem **Token des anmeldenden Plex-Nutzers**. Server-Identität wird
abgeglichen; URLs aus Plex-Ressourcen werden nicht als Ziel übernommen.
Verknüpfungen werden ausschließlich anhand Provider + bestätigter externer ID gefunden,
niemals anhand einer gleichen E-Mail. Registrierung erstellt keinen ersten Owner.

## Gemeinsamer PostgreSQL-Textkatalog

Nach `AddJularrServices(...)` registriert der Host einmal alle englischen Frontend-Texte.
Referenz: [Frontend-Skeletons #960](https://github.com/Juloc/Jularr/pull/960).
`englishTexts` unten ist die vereinigte Schlüssel/Englisch-Liste aus dessen
ConsumerSources, AdminSources und englischen Shell-/Login-Texten, kein zusätzlicher Store.

```csharp
using Jularr.Backend.Data.Common;
using Jularr.Backend.Service.Core.Localization;

builder.Services.AddJularrLocalization(
    englishTexts.Select(entry => new UiTextResource(entry.Key, entry.Value)));
```

Backend-Fehlerressourcen werden automatisch ergänzt. Widersprüchliches Englisch für
denselben Schlüssel wird abgelehnt. Beim Hoststart werden Ressourcen idempotent
synchronisiert, nie das Schema installiert/migriert. Neue Texte brauchen keine SQL-Importe;
entfernte Deklarationen werden nicht gelöscht. Das frische Schema muss ausdrücklich
installiert sein; bestehende aktive Datenbanken werden ohne ausdrücklich genehmigten Migrationsplan nicht verändert.

Razor injiziert `ReadUiTextsV1` aus `Jularr.Backend.Service.Public.Localization.V1`,
lädt einmal pro Request und verwendet danach synchrone String-Lookups:

```csharp
using Jularr.Backend.Data.Public.Localization.V1;

var texts = await readUiTexts.ExecuteAsync<ReadUiTextsResultV1>(
    new ReadUiTextsParametersV1(profile.UiLocaleId), cancellationToken);
var heading = texts["discover.title"];
```

`ReadUiTextsResultV1` enthält `UiLocaleId`, `Locale`,
`IsRightToLeft`, die opake `Version` und `Texts`. Fehlende Schlüssel liefern ihren
Schlüssel; die normalen Strings müssen wie sonst durch Razor HTML-kodiert werden.
Der Host wählt die anonyme Kultur, z. B. anhand Accept-Language. `ReadUiLocalesV1`
liefert die aktivierten Sprachkennungen und IDs für diese Auswahl und die Sprachliste:
`await readUiLocales.ExecuteAsync<BaseDataList<UiLocaleDetailsV1>>(cancellationToken: cancellationToken)`.
Auch anonyme Textaufrufe verwenden die gewählte ID; für Englisch dessen Katalog-ID,
keine hart codierte `1`. Profile bleiben ID-basiert.
Das Request-Bundle wird auch im Layout wiederverwendet; keine HTTP-/JS-Sprachanfragen.

Fallback je Schlüssel: exakte aktivierte Sprache → aktivierte Elternsprache →
englischer DB-Originaltext. Generated/Reviewed brauchen aktuelle MessageVersion;
Outdated/Missing werden übersprungen. Manual bleibt auch bei verändertem Original
verwendbar und wird nie automatisch überschrieben. Fehlende Übersetzungszeilen sind Missing.
Der sprachweise Cache ist auf ungefähr 4 MiB begrenzt und enthält keine Beschreibungen.
Sprachpakete und Sprachliste werden höchstens 30 Sekunden wiederverwendet und dann
beim nächsten Bedarf neu geladen. Warm Requests öffnen keine DB-Verbindung, laufen
aber durch denselben Public-Gate und dieselbe Feldvalidierung. Die gemeinsame
Read-Transaction wird erst beim ersten SQL-Aufruf geöffnet; Writes bleiben unverändert.
Nach Änderungen gilt diese maximale Cache-Verzögerung.

Die statische SELECT-Abfrage steht direkt im Public-Service auf `sql.Statement`.
PostgreSQL bestimmt die BCP-47-Elterncodes durch sukzessives Entfernen des letzten
Tag-Segments, priorisiert gültige Übersetzungen mit `DISTINCT ON` und verwendet
`COALESCE` für den englischen Originaltext. `jsonb_object_agg` liefert das komplette
aufgelöste Paket in einer Abfrage; keine C#-Fallback-Schleifen oder inneren Connections.
Externe Clients nutzen dieselben Services über `GET /api/v1/localization/locales`
und `GET /api/v1/localization/texts/{uiLocaleId:long}`. Razor macht dafür keinen HTTP-Aufruf.

KI-Kontext liegt nur in `UiTranslationMessages.Description`. Neue Schlüssel starten
ohne Beschreibung; die Synchronisierung erfindet und überschreibt sie nicht.
`Service.Admin.Localization.V1` bietet `ReadUiMessagesV1`, `ReadUiMessageV1`,
`UpdateUiDescriptionV1` und `SaveUiTranslationV1` über den kanonischen Logic-Writer.
`/Admin/Localization` zeigt paginierte Originaltexte, gespeicherte Übersetzungen,
Status und Quellversion. Beschreibungen und manuelle Übersetzungen sind editierbar;
Quell- und Übersetzungsversionen verhindern veraltetes Überschreiben. Benannte
Platzhalter wie `{name}` werden geprüft. `TranslationVersion = null` bedeutet eine
neue Übersetzung, nicht bedingungsloses Überschreiben. Nur aktivierte Sprachen sind
beschreibbar. Beschreibungen gehören zur globalen Quelle, nicht zu einer Sprache:
`PUT /api/v1/admin/localization/messages/{uiTranslationMessageId}/description`.
`/Admin/Languages` nutzt die Admin-Services `ReadUiLocalesV1`, `CreateUiLocaleV1`
und `UpdateUiLocaleV1`: Sprachkennung, Anzeigename, Richtung und Aktivierung.
API: `GET|POST /api/v1/admin/localization/locales`,
`PUT /api/v1/admin/localization/locales/{uiLocaleId}`. Die kanonische Field-Validierung
akzeptiert vom Server unterstützte .NET-Sprachkennungen und normalisiert deren
Schreibweise. Versionsprüfung schützt Änderungen; Englisch bleibt aktiviert.
Das Abschalten der Profile-Sprache erhält weiterhin den Elternsprach-Fallback.
KI-Anforderung ist noch nicht implementiert.
Normale Seitenaufrufe und Hoststart führen keine KI-Übersetzung aus.

ProblemDetails enthält `code`, `resourceKey`, `traceId` und bei Feldfehlern `errors`
(Codes) plus `errorResourceKeys`. Der gemeinsame Katalog enthält `errors.*`; es gibt
keine lokalisierte Exception oder zweite Fehlerübersetzung. Für direkte Razor-Aufrufe
liefert `ServiceErrorResources.GetKey(code)` denselben Schlüssel.

Offline-Vorbereitung: `Texts` ist ein vollständiges aufgelöstes Sprachpaket, nicht nur
eine Seite. `Version` berücksichtigt alle Fallback-Schichten. Ein späterer Offline-Sync
kann pro lokalem Profile komplette Pakete speichern und gleiche Sprachen deduplizieren.
Export, Offline-Speicher und Synchronisierung sind noch nicht implementiert.

Das Frontend registriert seine englischen Deklarationen über `UiResources.English`.
`UiText` lädt den gemeinsamen Katalog über die Public-Services und teilt das Paket
zwischen Seite und Layout. Es gibt keinen separaten Frontend-Übersetzungsspeicher.

## Prüfung und offene Integration

`dotnet build src/Jularr.Backend/Jularr.Backend.csproj` baut nur die Bibliothek.
Betroffene Tests liegen unter `tests/Jularr.Backend.Tests`; PostgreSQL-Tests verlangen
`JULARR_TEST_DB` auf `127.0.0.1:15433`, Benutzer `jularr_test`, Administrationsdatenbank
`jularr_test_admin`. Sie erstellen und entfernen nur eigene zufällig benannte Datenbanken.

Frische Instanzen öffnen über die Anmeldung `/Setup`. Dort erstellt der Benutzer
den ersten Owner ohne Einrichtungscode; Account, Passwort, eigenes Profile,
AccountProfiles-Zuordnung und Anmeldung werden gemeinsam gespeichert. Eine dauerhafte
Setup-Markierung verhindert weitere öffentliche Owner-Erstellungen, auch bei parallelen
Anfragen. Passwortregeln und Bestätigung kommen aus dem Backend-Datenvertrag.
Voraussetzung bleiben die explizite Datenbankkonfiguration und die installierte
frische Baseline; der Host installiert kein Schema. Nach diesem ersten Schritt öffnet
sich die Storage-Verbindungsseite. Weitere Wizard-Schritte und die abschließende
Setup-Freigabe sind noch nicht verbunden.

Noch offen: weitere Setup-Konfiguration und Systemprüfungen, fachliche Medien-Admin-Operationen,
E-Mail-Verifizierungs-Oberfläche, 2FA/WebAuthn-Anmeldeablauf,
Profile-Auswahl mit PIN, vollständige Profile-Verwaltung und alte Android-/TV-Verbraucher. Accounts mit bestätigter
2FA werden derzeit ohne Anmeldung abgelehnt, nicht am zweiten Faktor vorbeigeführt.
Plex wurde mit kontrollierten Provider-Antworten getestet, noch nicht gegen eine echte Installation.
Details/Watchlist, manuelle Medienverwaltung und Requests/Wanted verwenden echte
Services. Der Player spielt kompatible Dateien direkt (Direct Play mit HTTP-Range),
setzt pro Profil exakt fort und markiert nur ein echtes Ende als gesehen. Andere
Dateien laufen als HLS: FFmpeg kopiert passende Spuren (Remux) oder wandelt nach
H.264/AAC (Transcode), erzeugt Segmente erst bei Bedarf und begrenzt Vorlauf und
parallele Jobs. Konfiguration: `Media:TranscodeCachePath`, `Media:MaxTranscodes`, optional
`Media:VideoEncoderArguments` und `Media:HardwareAccelerationArguments` mit Software-Fallback; sie gelten als
Vorgaben, solange der Owner auf Admin → System → Transcoding nichts anderes speichert (Beschleunigung
Automatisch/Software/VAAPI/QSV/NVENC, gleichzeitige Umwandlungen in 1080p-Einheiten, Leiter niedrigerer Qualitäten).
Ein Benchmark auf Abruf (nie beim Start) misst echte Test-Encodes aller vorhandenen Encoder und schlägt die beste
Beschleunigung und eine vorsichtige Höchstzahl vor. Ist die Grenze erreicht, spielt der Server eine leichtere Stufe
der Leiter, sonst meldet der Player „Server ausgelastet“; Direct Play und Remux zählen nie. Ein Konto mit
Transcoding-Vorrang (Owner standardmäßig) beendet dann die neueste Umwandlung eines Kontos ohne Vorrang.
Die Hardware-Pipelines (VAAPI, QSV, NVENC, VideoToolbox) sind hier nur gegen FFmpegs Ausgabe geprüft, nicht auf echter Hardware.
Vorschaubilder beim Spulen (Modul „Trickplay“, standardmäßig aus) rendert ein Hintergrund-Worker
mit FFmpeg nach `DataPath/trickplay`.
Metadaten-Spiegel ersetzen die Adressen von TMDB, MusicBrainz, AniList und Open Library über
`Providers:Tmdb`, `Providers:MusicBrainz`, `Providers:AniList` und `Providers:OpenLibrary` (HTTPS, auf dem eigenen Rechner auch HTTP).
Anime finden ihre TheTVDB-Serie über die [AniBridge-Mappings](https://github.com/anibridge/anibridge-mappings) (MIT, täglich geladen, Modul „AniList“; Adresse `Providers:AnimeMappings`).
Anime mit deutscher Synchro tragen auf Karten „DE“ und auf ihrer Seite „Deutsche Synchro“; der Discover-Filter „Deutsche Synchro“ zeigt nur sie (Modul „AniList“, täglich geladen; Adresse `Providers:AnimeDubs`).
Dub data © [MyDubList](https://mydublist.com) ([CC BY 4.0](https://creativecommons.org/licenses/by/4.0/)); Jularr behält davon nur die AniList-Einträge mit deutscher Synchro, die mindestens zwei Quellen bestätigen.
Filme nennen ihre TMDB-Filmreihe (Modul „Franchises“, eigene Seite `/Franchise/{id}`). Jede Datei
behält die Release-Angaben ihres Namens (Gruppe, Qualität, Edition, Proper); Admin → Bibliothek → Benennung
legt die Namen von Film- und Folgendateien mit Sonarr-artigen Platzhaltern fest. Ein selbstsigniertes
DSM-Zertifikat vertraut Jularr erst, nachdem der Owner seinen Fingerabdruck auf der Speicher-Seite bestätigt hat.
Fehlende Untertitel der gewünschten Sprachen (Modul „Untertitel“, standardmäßig aus) holt Jularr von Anbietern, die wie
Indexer verwaltet werden (OpenSubtitles.com, SubDL), und legt sie als `<Video>.<Sprache>.srt` neben das Video.
Razor-Integrationstests verwenden ausschließlich isoliertes PostgreSQL
und verlangen vorher `npm run build` im Frontend für die echten Asset-Manifeste.

Bei Buch-Requests ist die Sprache eine Zulassungsregel: die gewünschten Sprachen werden vor Quellenpriorität ausgewählt; im flexiblen Standard die Originalsprache und danach jede andere Sprache folgen; der strikte Modus akzeptiert nur gewünschte Sprachen. Unbekannte oder nicht erlaubte Sprachen bleiben für die manuelle Prüfung sichtbar; fehlende Sprachangaben werden nicht als Originalsprache angenommen. Die Suche wertet weitere Titelvarianten aus, bevor sie auf eine Fallbacksprache zurückfällt.

Arr+ betreibt Jularr vollständig selbst. Nativer Downloader und optionale externe
Downloader wie SABnzbd verwenden dieselbe Pipeline. Der native Downloader nutzt
News-Server (`nntp://` oder `nntps://`, Login, Verbindungen) unter `/Admin/Acquisition`;
Reparatur und Entpacken übernehmen par2 und 7-Zip aus dem Image. Ohne diese Programme warten
beschädigte oder gepackte Downloads mit Hinweis. Sonarr/Radarr/Prowlarr dienen
nur einer ausdrücklich gewählten einmaligen Übernahme (`/Admin/Acquisition/Takeover`:
Vorschau, dann Übernahme von Indexern, SABnzbd und fehlenden Titeln), nicht dem laufenden Betrieb.
Der Player wird von Jularr selbst gehostet; vorhandene Dev-Technik ist Referenz.

Der Update-Pfad verwendet eine versionierte
Schemahistorie: das Schema ist eingefroren, Änderungen sind nummerierte Migrationen
(`database/migrations`). Neue Migrationen laufen beim Start automatisch, nach einem
automatischen Backup (Datenbank und Schlüssel); ohne Backup oder bei einer fehlgeschlagenen
Migration wird alles zurückgerollt, Jularr startet nicht und zeigt eine Wartungsseite.
Ein Release ist ein Git-Tag `vX.Y.Z`; der Workflow baut das Image und veröffentlicht `ghcr.io/juloc/jularr:X.Y.Z`
(und `latest`). Ablauf von Migration und Release: [Entwicklung](docs/DEVELOPMENT.md).

Backups (`/Admin/Backup`) sichern die Datenbank mit `pg_dump` samt
Schlüsselbund in `DataPath/backups` (abweichend `Backup:Path`, oder ein Ordner, der unter `/Admin/Backup` gewählt wird;
im Container muss er gemountet sein); automatisch im
Intervall der Instanz-Einstellungen (Standard 24 Stunden, 0 aus). Jedes Backup trägt seine Art (Automatisch, Update vor einer
Migration, Manuell über „Jetzt sichern“); von automatischen und Update-Backups bleiben die neuesten (Standard 3, mindestens 1),
aufgeräumt wird nach jedem davon. Manuelle Backups zählen nicht mit und werden nur von Hand gelöscht.
Ein Backup derselben Jularr-Version stellt `pg_restore` nur in der
Einrichtung wieder her (`/Setup/Backup`); danach Jularr neu starten. Mit `Backup:Passphrase` liegt der
Schlüsselbund nur verschlüsselt im Backup (AES-GCM, Schlüssel per PBKDF2) und die Wiederherstellung fragt
nach der Passphrase; ohne sie enthält der Backup-Ordner die Schlüssel für gespeicherte Zugangsdaten offen
und muss geschützt liegen.
