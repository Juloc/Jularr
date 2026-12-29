import Foundation

/// The words of the connect pages. Before a connection there are only these German, English and Indonesian ones;
/// afterwards the server's `tv.` texts replace those that say the same on any device.
struct ConnectTexts: Equatable, Sendable {
    /// The device's first language, as "de" or "id"; anything else reads English.
    var language = String(Locale.preferredLanguages.first?.prefix(2) ?? "en")
    var server: [String: String] = [:]

    private func text(_ de: String, _ en: String, _ id: String, key: String? = nil) -> String {
        key.flatMap { server[$0] } ?? (language == "de" ? de : language == "id" ? id : en)
    }

    var connectTitle: String { text("Mit Jularr verbinden", "Connect to Jularr", "Hubungkan ke Jularr") }
    var serverAddress: String { text("Serveradresse", "Server address", "Alamat server") }
    var next: String { text("Weiter", "Continue", "Lanjutkan") }
    var connecting: String { text("Verbindung wird hergestellt …", "Connecting …", "Menghubungkan…") }

    var homeNetwork: String { text("Im Heimnetz", "In your home network", "Di jaringan rumah") }
    var searching: String { text("Server wird gesucht …", "Looking for a server …", "Mencari server…") }
    var noneFound: String { text("Kein Server gefunden. Gib die Adresse von Hand ein.", "No server found. Enter the address by hand.", "Server tidak ditemukan. Masukkan alamatnya secara manual.") }
    var searchAgain: String { text("Erneut suchen", "Search again", "Cari Lagi") }
    var searchDenied: String {
        text("Jularr darf dein Heimnetz nicht durchsuchen. Erlaube es in den Einstellungen oder gib die Adresse von Hand ein.",
             "Jularr may not search your home network. Allow it in Settings or enter the address by hand.",
             "Jularr tidak diizinkan mencari di jaringan rumah Anda. Izinkan di Pengaturan atau masukkan alamatnya secara manual.")
    }
    var openSettings: String { text("Einstellungen öffnen", "Open Settings", "Buka Pengaturan") }

    var pairTitle: String { text("Gerät koppeln", "Pair this device", "Pasangkan perangkat ini") }
    var pairHint: String { text("Melde dich im Browser an. Der Code ist schon eingetragen.", "Sign in in the browser. The code is already filled in there.", "Masuk di browser. Kodenya sudah terisi di sana.") }
    var gettingCode: String { text("Code wird angefordert …", "Getting a code …", "Meminta kode…") }
    var openBrowser: String { text("Im Browser anmelden", "Sign in in the browser", "Masuk di Browser") }
    var newCode: String { text("Neuer Code", "New code", "Kode Baru") }
    var codeExpired: String { text("Der Code ist abgelaufen.", "The code has expired.", "Kode sudah kedaluwarsa.") }
    var codeRefused: String { text("Die Kopplung wurde abgelehnt.", "Pairing was refused.", "Pemasangan ditolak.") }
    var code: String { text("Code", "Code", "Kode") }
    var tryAgain: String { text("Erneut versuchen", "Try again", "Coba Lagi") }

    func validFor(minutes: Int) -> String {
        minutes == 1
            ? text("Noch 1 Minute gültig", "Valid for 1 more minute", "Berlaku 1 menit lagi")
            : text("Noch \(minutes) Minuten gültig", "Valid for \(minutes) more minutes", "Berlaku \(minutes) menit lagi")
    }

    var who: String { text("Wer schaut?", "Who is watching?", "Siapa yang menonton?", key: "tv.account_who") }
    var addAccount: String { text("Account hinzufügen", "Add account", "Tambah Akun", key: "tv.account_add") }
    var switchAccount: String { text("Account wechseln", "Switch account", "Ganti Akun", key: "tv.settings_switch_account") }
    var account: String { text("Account", "Account", "Akun") }
    var signOut: String { text("Abmelden", "Sign out", "Keluar", key: "tv.profile_sign_out") }
    var signedOut: String { text("Abgemeldet", "Signed out", "Sudah keluar") }
    var cancel: String { text("Abbrechen", "Cancel", "Batal") }
    var pair: String { text("Koppeln", "Pair", "Pasangkan") }
    var pairAgain: String { text("Bitte kopple diesen Account neu.", "Please pair this account again.", "Silakan pasangkan akun ini lagi.") }

    func signOutQuestion(device: String) -> String { text("Auf diesem \(device) abmelden?", "Sign out on this \(device)?", "Keluar dari akun di \(device) ini?") }
    func isSignedOut(_ name: String) -> String { text("\(name) ist abgemeldet", "\(name) is signed out", "\(name) sudah keluar") }

    func message(for problem: ConnectProblem) -> String {
        switch problem {
        case .invalidAddress: text("Das ist keine gültige Adresse.", "This is not a valid address.", "Alamat ini tidak valid.")
        case .insecureRemote: text("Außerhalb deines Heimnetzes ist eine Adresse mit https nötig.", "Outside the home network only https works.", "Di luar jaringan rumah, hanya https yang berfungsi.")
        case .noServer: text("Unter dieser Adresse antwortet kein Jularr-Server.", "No Jularr server answers at this address.", "Tidak ada server Jularr yang merespons di alamat ini.")
        case .insecure: text("Die sichere Verbindung ist fehlgeschlagen. Prüfe das Zertifikat des Servers.", "The secure connection failed. Check the server's certificate.", "Koneksi aman gagal. Periksa sertifikat server.")
        case .busy: text("Der Server ist gerade ausgelastet. Versuch es gleich noch einmal.", "The server is busy. Try again in a moment.", "Server sedang sibuk. Coba lagi sebentar lagi.")
        case .tooOld: text("Auf dem Server läuft eine zu alte Version. Bitte aktualisiere Jularr dort.", "This server is too old for the app. Please update Jularr.", "Versi server ini terlalu lama untuk aplikasi. Silakan perbarui Jularr.")
        case .pairingOff: text("Das Koppeln ist auf diesem Server ausgeschaltet.", "Pairing is turned off on this server.", "Pemasangan perangkat dinonaktifkan di server ini.")
        case .notSaved: text("Die Anmeldung konnte nicht gespeichert werden.", "The sign-in could not be saved.", "Info masuk tidak dapat disimpan.")
        case .serverError: text("Der Server hat mit einem Fehler geantwortet.", "The server answered with an error.", "Server merespons dengan kesalahan.")
        }
    }
}
