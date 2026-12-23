import Foundation

/// The words of the connect pages. Before a connection there are only these German and English ones;
/// afterwards the server's `tv.` texts replace those that say the same on any device.
struct ConnectTexts: Equatable, Sendable {
    var german = Locale.preferredLanguages.first?.hasPrefix("de") ?? false
    var server: [String: String] = [:]

    private func text(_ de: String, _ en: String, key: String? = nil) -> String {
        key.flatMap { server[$0] } ?? (german ? de : en)
    }

    var connectTitle: String { text("Mit Jularr verbinden", "Connect to Jularr") }
    var serverAddress: String { text("Serveradresse", "Server address") }
    var next: String { text("Weiter", "Continue") }
    var connecting: String { text("Verbindung wird hergestellt …", "Connecting …") }

    var homeNetwork: String { text("Im Heimnetz", "In your home network") }
    var searching: String { text("Server wird gesucht …", "Looking for a server …") }
    var noneFound: String { text("Kein Server gefunden. Gib die Adresse von Hand ein.", "No server found. Enter the address by hand.") }
    var searchAgain: String { text("Erneut suchen", "Search again") }
    var searchDenied: String {
        text("Jularr darf dein Heimnetz nicht durchsuchen. Erlaube es in den Einstellungen oder gib die Adresse von Hand ein.",
             "Jularr may not search your home network. Allow it in Settings or enter the address by hand.")
    }
    var openSettings: String { text("Einstellungen öffnen", "Open Settings") }

    var pairTitle: String { text("Gerät koppeln", "Pair this device") }
    var pairHint: String { text("Melde dich im Browser an. Der Code ist schon eingetragen.", "Sign in in the browser. The code is already filled in there.") }
    var gettingCode: String { text("Code wird angefordert …", "Getting a code …") }
    var openBrowser: String { text("Im Browser anmelden", "Sign in in the browser") }
    var newCode: String { text("Neuer Code", "New code") }
    var codeExpired: String { text("Der Code ist abgelaufen.", "The code has expired.") }
    var codeRefused: String { text("Die Kopplung wurde abgelehnt.", "Pairing was refused.") }
    var code: String { text("Code", "Code") }
    var tryAgain: String { text("Erneut versuchen", "Try again") }

    func validFor(minutes: Int) -> String {
        minutes == 1
            ? text("Noch 1 Minute gültig", "Valid for 1 more minute")
            : text("Noch \(minutes) Minuten gültig", "Valid for \(minutes) more minutes")
    }

    var who: String { text("Wer schaut?", "Who is watching?", key: "tv.account_who") }
    var addAccount: String { text("Account hinzufügen", "Add account", key: "tv.account_add") }
    var switchAccount: String { text("Account wechseln", "Switch account", key: "tv.settings_switch_account") }
    var account: String { text("Account", "Account") }
    var signOut: String { text("Abmelden", "Sign out", key: "tv.profile_sign_out") }
    var signedOut: String { text("Abgemeldet", "Signed out") }
    var cancel: String { text("Abbrechen", "Cancel") }
    var pair: String { text("Koppeln", "Pair") }
    var pairAgain: String { text("Bitte kopple diesen Account neu.", "Please pair this account again.") }

    func signOutQuestion(device: String) -> String { text("Auf diesem \(device) abmelden?", "Sign out on this \(device)?") }
    func isSignedOut(_ name: String) -> String { text("\(name) ist abgemeldet", "\(name) is signed out") }

    func message(for problem: ConnectProblem) -> String {
        switch problem {
        case .invalidAddress: text("Das ist keine gültige Adresse.", "This is not a valid address.")
        case .insecureRemote: text("Außerhalb deines Heimnetzes ist eine Adresse mit https nötig.", "Outside the home network only https works.")
        case .noServer: text("Unter dieser Adresse antwortet kein Jularr-Server.", "No Jularr server answers at this address.")
        case .insecure: text("Die sichere Verbindung ist fehlgeschlagen. Prüfe das Zertifikat des Servers.", "The secure connection failed. Check the server's certificate.")
        case .busy: text("Der Server ist gerade ausgelastet. Versuch es gleich noch einmal.", "The server is busy. Try again in a moment.")
        case .tooOld: text("Auf dem Server läuft eine zu alte Version. Bitte aktualisiere Jularr dort.", "This server is too old for the app. Please update Jularr.")
        case .pairingOff: text("Das Koppeln ist auf diesem Server ausgeschaltet.", "Pairing is turned off on this server.")
        case .notSaved: text("Die Anmeldung konnte nicht gespeichert werden.", "The sign-in could not be saved.")
        case .serverError: text("Der Server hat mit einem Fehler geantwortet.", "The server answered with an error.")
        }
    }
}
