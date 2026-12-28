/// Language codes the way the website reads them: three-letter and regional codes become the two letters of the language.
enum Language {
    /// ISO 639-2 (bibliographic and terminology codes, and the withdrawn ones old files have) to ISO 639-1.
    private static let threeLetter: [Substring: String] = Dictionary(uniqueKeysWithValues: """
        aar:aa abk:ab ave:ae afr:af aka:ak amh:am arg:an ara:ar asm:as ava:av aym:ay aze:az bak:ba bel:be bul:bg bih:bh bis:bi bam:bm ben:bn tib:bo bod:bo
        bre:br bos:bs cat:ca che:ce cha:ch cos:co cre:cr cze:cs ces:cs chu:cu chv:cv wel:cy cym:cy dan:da ger:de deu:de div:dv dzo:dz ewe:ee gre:el ell:el eng:en
        epo:eo spa:es est:et baq:eu eus:eu per:fa fas:fa ful:ff fin:fi fij:fj fao:fo fre:fr fra:fr fry:fy gle:ga gla:gd glg:gl grn:gn guj:gu glv:gv hau:ha heb:he
        hin:hi hmo:ho hrv:hr scr:hr hat:ht hun:hu arm:hy hye:hy her:hz ina:ia ind:id ile:ie ibo:ig iii:ii ipk:ik ido:io ice:is isl:is ita:it iku:iu jpn:ja jav:jv
        geo:ka kat:ka kon:kg kik:ki kua:kj kaz:kk kal:kl khm:km kan:kn kor:ko kau:kr kas:ks kur:ku kom:kv cor:kw kir:ky lat:la ltz:lb lug:lg lim:li lin:ln lao:lo
        lit:lt lub:lu lav:lv mlg:mg mah:mh mao:mi mri:mi mac:mk mkd:mk mal:ml mon:mn mar:mr may:ms msa:ms mlt:mt bur:my mya:my nau:na nob:nb nde:nd nep:ne ndo:ng
        dut:nl nld:nl nno:nn nor:no nbl:nr nav:nv nya:ny oci:oc oji:oj orm:om ori:or oss:os pan:pa pli:pi pol:pl pus:ps por:pt que:qu roh:rm run:rn rum:ro ron:ro
        mol:ro rus:ru kin:rw san:sa srd:sc snd:sd sme:se sag:sg sin:si slo:sk slk:sk slv:sl smo:sm sna:sn som:so alb:sq sqi:sq srp:sr scc:sr ssw:ss sot:st sun:su
        swe:sv swa:sw tam:ta tel:te tgk:tg tha:th tir:ti tuk:tk tgl:tl tsn:tn ton:to tur:tr tso:ts tat:tt twi:tw tah:ty uig:ug ukr:uk urd:ur uzb:uz ven:ve vie:vi
        vol:vo wln:wa wol:wo xho:xh yid:yi yor:yo zha:za chi:zh zho:zh zul:zu
        """.split(whereSeparator: \.isWhitespace).map { ($0.prefix(3), String($0.suffix(2))) })

    /// Undetermined, several, no linguistic content, not coded.
    private static let noLanguage: Set<String> = ["und", "mul", "zxx", "mis"]

    /// The countries of the website's flags (base, LanguageFlags).
    private static let countries: [String: String] = [
        "de": "de", "en": "gb", "ja": "jp", "ko": "kr", "zh": "cn", "fr": "fr", "es": "es", "it": "it", "pt": "pt",
        "ru": "ru", "nl": "nl", "pl": "pl", "tr": "tr", "sv": "se", "da": "dk", "no": "no", "nb": "no", "nn": "no",
        "fi": "fi", "cs": "cz", "sk": "sk", "hu": "hu", "ro": "ro", "bg": "bg", "el": "gr", "uk": "ua", "he": "il",
        "ar": "sa", "hi": "in", "th": "th", "vi": "vn", "id": "id", "ms": "my", "hr": "hr", "sr": "rs", "sl": "si",
        "et": "ee", "lv": "lv", "lt": "lt", "is": "is"
    ]

    /// The regions with a flag of their own.
    private static let regions: [String: Set<String>] = [
        "en": ["us", "ca", "au", "nz", "ie", "in"], "pt": ["br"], "es": ["mx"], "zh": ["tw", "hk"]
    ]

    private static func parts(_ value: String) -> [String] {
        value.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
            .split(whereSeparator: { $0 == "-" || $0 == "_" }).map(String.init)
    }

    /// The bare language, the one to compare with; empty where the value names none.
    static func code(_ value: String) -> String {
        guard let first = parts(value).first, !noLanguage.contains(first) else { return "" }
        return threeLetter[first[...]] ?? first
    }

    /// The bare language, with the region only where it has another flag ("pt-br"); empty where there is no language.
    static func tag(_ value: String) -> String {
        let code = code(value)
        guard let own = regions[code], let region = parts(value).dropFirst().first(where: own.contains) else { return code }
        return "\(code)-\(region)"
    }

    /// The tags of the values that name a language.
    static func tags(_ values: [String]) -> [String] { values.map(tag).filter { !$0.isEmpty } }

    /// The ISO 3166 country whose flag stands for the language; nil where the website has none.
    static func country(_ value: String) -> String? {
        let parts = tag(value).split(separator: "-").map(String.init)
        if parts.count > 1 { return parts[1] }
        return parts.first.flatMap { countries[$0] }
    }
}
