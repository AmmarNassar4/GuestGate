using System.Text;

namespace GuestGate.Api.Services;

// Length = expected national number length (most common); 0 = variable.
public sealed record PhoneCountry(string Code, string NameAr, string NameEn, string Dial, string Flag, int Length);

public sealed record PhoneParseResult(
    string Country,
    string Dial,
    string Flag,
    string CountryName,
    string National,
    string Display,
    string E164,
    int ExpectedLength,
    string Status,
    string Message,
    bool Valid,
    bool CountryDetected);

// Single source of truth for mobile numbers: the kiosk/mobile pages only send what
// the guest typed plus the selected country, and everything else (dial-code
// detection, Arabic-Indic digits, leading zeros, length rules, E.164) happens here.
internal static class PhoneNumbers
{
    public const string DefaultCountryCode = "SA";

    public static IReadOnlyList<PhoneCountry> Countries { get; } = new PhoneCountry[]
    {
        new("AF", "أفغانستان", "Afghanistan", "93", "🇦🇫", 9),
        new("AL", "ألبانيا", "Albania", "355", "🇦🇱", 9),
        new("DZ", "الجزائر", "Algeria", "213", "🇩🇿", 9),
        new("AS", "ساموا الأمريكية", "American Samoa", "1684", "🇦🇸", 7),
        new("AD", "أندورا", "Andorra", "376", "🇦🇩", 6),
        new("AO", "أنغولا", "Angola", "244", "🇦🇴", 9),
        new("AI", "أنغويلا", "Anguilla", "1264", "🇦🇮", 7),
        new("AG", "أنتيغوا وبربودا", "Antigua and Barbuda", "1268", "🇦🇬", 7),
        new("AR", "الأرجنتين", "Argentina", "54", "🇦🇷", 10),
        new("AM", "أرمينيا", "Armenia", "374", "🇦🇲", 8),
        new("AW", "أروبا", "Aruba", "297", "🇦🇼", 7),
        new("AU", "أستراليا", "Australia", "61", "🇦🇺", 9),
        new("AT", "النمسا", "Austria", "43", "🇦🇹", 11),
        new("AZ", "أذربيجان", "Azerbaijan", "994", "🇦🇿", 9),
        new("BS", "الباهاما", "Bahamas", "1242", "🇧🇸", 7),
        new("BH", "البحرين", "Bahrain", "973", "🇧🇭", 8),
        new("BD", "بنغلاديش", "Bangladesh", "880", "🇧🇩", 10),
        new("BB", "باربادوس", "Barbados", "1246", "🇧🇧", 7),
        new("BY", "بيلاروس", "Belarus", "375", "🇧🇾", 9),
        new("BE", "بلجيكا", "Belgium", "32", "🇧🇪", 9),
        new("BZ", "بليز", "Belize", "501", "🇧🇿", 7),
        new("BJ", "بنين", "Benin", "229", "🇧🇯", 8),
        new("BM", "برمودا", "Bermuda", "1441", "🇧🇲", 7),
        new("BT", "بوتان", "Bhutan", "975", "🇧🇹", 8),
        new("BO", "بوليفيا", "Bolivia", "591", "🇧🇴", 8),
        new("BA", "البوسنة والهرسك", "Bosnia and Herzegovina", "387", "🇧🇦", 8),
        new("BW", "بوتسوانا", "Botswana", "267", "🇧🇼", 8),
        new("BR", "البرازيل", "Brazil", "55", "🇧🇷", 11),
        new("IO", "إقليم المحيط الهندي البريطاني", "British Indian Ocean Territory", "246", "🇮🇴", 7),
        new("VG", "جزر العذراء البريطانية", "British Virgin Islands", "1284", "🇻🇬", 7),
        new("BN", "بروناي", "Brunei", "673", "🇧🇳", 7),
        new("BG", "بلغاريا", "Bulgaria", "359", "🇧🇬", 9),
        new("BF", "بوركينا فاسو", "Burkina Faso", "226", "🇧🇫", 8),
        new("BI", "بوروندي", "Burundi", "257", "🇧🇮", 8),
        new("KH", "كمبوديا", "Cambodia", "855", "🇰🇭", 9),
        new("CM", "الكاميرون", "Cameroon", "237", "🇨🇲", 9),
        new("CA", "كندا", "Canada", "1", "🇨🇦", 10),
        new("CV", "الرأس الأخضر", "Cape Verde", "238", "🇨🇻", 7),
        new("KY", "جزر كايمان", "Cayman Islands", "1345", "🇰🇾", 7),
        new("CF", "جمهورية أفريقيا الوسطى", "Central African Republic", "236", "🇨🇫", 8),
        new("TD", "تشاد", "Chad", "235", "🇹🇩", 8),
        new("CL", "تشيلي", "Chile", "56", "🇨🇱", 9),
        new("CN", "الصين", "China", "86", "🇨🇳", 11),
        new("CO", "كولومبيا", "Colombia", "57", "🇨🇴", 10),
        new("KM", "جزر القمر", "Comoros", "269", "🇰🇲", 7),
        new("CG", "الكونغو", "Congo", "242", "🇨🇬", 9),
        new("CD", "الكونغو الديمقراطية", "DR Congo", "243", "🇨🇩", 9),
        new("CK", "جزر كوك", "Cook Islands", "682", "🇨🇰", 5),
        new("CR", "كوستاريكا", "Costa Rica", "506", "🇨🇷", 8),
        new("CI", "ساحل العاج", "Ivory Coast", "225", "🇨🇮", 10),
        new("HR", "كرواتيا", "Croatia", "385", "🇭🇷", 9),
        new("CU", "كوبا", "Cuba", "53", "🇨🇺", 8),
        new("CW", "كوراساو", "Curaçao", "599", "🇨🇼", 7),
        new("CY", "قبرص", "Cyprus", "357", "🇨🇾", 8),
        new("CZ", "التشيك", "Czech Republic", "420", "🇨🇿", 9),
        new("DK", "الدنمارك", "Denmark", "45", "🇩🇰", 8),
        new("DJ", "جيبوتي", "Djibouti", "253", "🇩🇯", 8),
        new("DM", "دومينيكا", "Dominica", "1767", "🇩🇲", 7),
        new("DO", "جمهورية الدومينيكان", "Dominican Republic", "1809", "🇩🇴", 7),
        new("EC", "الإكوادور", "Ecuador", "593", "🇪🇨", 9),
        new("EG", "مصر", "Egypt", "20", "🇪🇬", 10),
        new("SV", "السلفادور", "El Salvador", "503", "🇸🇻", 8),
        new("GQ", "غينيا الاستوائية", "Equatorial Guinea", "240", "🇬🇶", 9),
        new("ER", "إريتريا", "Eritrea", "291", "🇪🇷", 7),
        new("EE", "إستونيا", "Estonia", "372", "🇪🇪", 8),
        new("SZ", "إسواتيني", "Eswatini", "268", "🇸🇿", 8),
        new("ET", "إثيوبيا", "Ethiopia", "251", "🇪🇹", 9),
        new("FK", "جزر فوكلاند", "Falkland Islands", "500", "🇫🇰", 5),
        new("FO", "جزر فارو", "Faroe Islands", "298", "🇫🇴", 6),
        new("FJ", "فيجي", "Fiji", "679", "🇫🇯", 7),
        new("FI", "فنلندا", "Finland", "358", "🇫🇮", 9),
        new("FR", "فرنسا", "France", "33", "🇫🇷", 9),
        new("GF", "غويانا الفرنسية", "French Guiana", "594", "🇬🇫", 9),
        new("PF", "بولينيزيا الفرنسية", "French Polynesia", "689", "🇵🇫", 8),
        new("GA", "الغابون", "Gabon", "241", "🇬🇦", 7),
        new("GM", "غامبيا", "Gambia", "220", "🇬🇲", 7),
        new("GE", "جورجيا", "Georgia", "995", "🇬🇪", 9),
        new("DE", "ألمانيا", "Germany", "49", "🇩🇪", 11),
        new("GH", "غانا", "Ghana", "233", "🇬🇭", 9),
        new("GI", "جبل طارق", "Gibraltar", "350", "🇬🇮", 8),
        new("GR", "اليونان", "Greece", "30", "🇬🇷", 10),
        new("GL", "غرينلاند", "Greenland", "299", "🇬🇱", 6),
        new("GD", "غرينادا", "Grenada", "1473", "🇬🇩", 7),
        new("GP", "غوادلوب", "Guadeloupe", "590", "🇬🇵", 9),
        new("GU", "غوام", "Guam", "1671", "🇬🇺", 7),
        new("GT", "غواتيمالا", "Guatemala", "502", "🇬🇹", 8),
        new("GN", "غينيا", "Guinea", "224", "🇬🇳", 9),
        new("GW", "غينيا بيساو", "Guinea-Bissau", "245", "🇬🇼", 9),
        new("GY", "غيانا", "Guyana", "592", "🇬🇾", 7),
        new("HT", "هايتي", "Haiti", "509", "🇭🇹", 8),
        new("HN", "هندوراس", "Honduras", "504", "🇭🇳", 8),
        new("HK", "هونغ كونغ", "Hong Kong", "852", "🇭🇰", 8),
        new("HU", "المجر", "Hungary", "36", "🇭🇺", 9),
        new("IS", "آيسلندا", "Iceland", "354", "🇮🇸", 7),
        new("IN", "الهند", "India", "91", "🇮🇳", 10),
        new("ID", "إندونيسيا", "Indonesia", "62", "🇮🇩", 10),
        new("IR", "إيران", "Iran", "98", "🇮🇷", 10),
        new("IQ", "العراق", "Iraq", "964", "🇮🇶", 10),
        new("IE", "أيرلندا", "Ireland", "353", "🇮🇪", 9),
        new("IL", "إسرائيل", "Israel", "972", "🇮🇱", 9),
        new("IT", "إيطاليا", "Italy", "39", "🇮🇹", 10),
        new("JM", "جامايكا", "Jamaica", "1876", "🇯🇲", 7),
        new("JP", "اليابان", "Japan", "81", "🇯🇵", 10),
        new("JO", "الأردن", "Jordan", "962", "🇯🇴", 9),
        new("KZ", "كازاخستان", "Kazakhstan", "7", "🇰🇿", 10),
        new("KE", "كينيا", "Kenya", "254", "🇰🇪", 9),
        new("KI", "كيريباتي", "Kiribati", "686", "🇰🇮", 5),
        new("XK", "كوسوفو", "Kosovo", "383", "🇽🇰", 8),
        new("KW", "الكويت", "Kuwait", "965", "🇰🇼", 8),
        new("KG", "قيرغيزستان", "Kyrgyzstan", "996", "🇰🇬", 9),
        new("LA", "لاوس", "Laos", "856", "🇱🇦", 10),
        new("LV", "لاتفيا", "Latvia", "371", "🇱🇻", 8),
        new("LB", "لبنان", "Lebanon", "961", "🇱🇧", 8),
        new("LS", "ليسوتو", "Lesotho", "266", "🇱🇸", 8),
        new("LR", "ليبيريا", "Liberia", "231", "🇱🇷", 8),
        new("LY", "ليبيا", "Libya", "218", "🇱🇾", 9),
        new("LI", "ليختنشتاين", "Liechtenstein", "423", "🇱🇮", 7),
        new("LT", "ليتوانيا", "Lithuania", "370", "🇱🇹", 8),
        new("LU", "لوكسمبورغ", "Luxembourg", "352", "🇱🇺", 9),
        new("MO", "ماكاو", "Macau", "853", "🇲🇴", 8),
        new("MG", "مدغشقر", "Madagascar", "261", "🇲🇬", 9),
        new("MW", "مالاوي", "Malawi", "265", "🇲🇼", 9),
        new("MY", "ماليزيا", "Malaysia", "60", "🇲🇾", 9),
        new("MV", "المالديف", "Maldives", "960", "🇲🇻", 7),
        new("ML", "مالي", "Mali", "223", "🇲🇱", 8),
        new("MT", "مالطا", "Malta", "356", "🇲🇹", 8),
        new("MH", "جزر مارشال", "Marshall Islands", "692", "🇲🇭", 7),
        new("MQ", "مارتينيك", "Martinique", "596", "🇲🇶", 9),
        new("MR", "موريتانيا", "Mauritania", "222", "🇲🇷", 8),
        new("MU", "موريشيوس", "Mauritius", "230", "🇲🇺", 8),
        new("YT", "مايوت", "Mayotte", "262", "🇾🇹", 9),
        new("MX", "المكسيك", "Mexico", "52", "🇲🇽", 10),
        new("FM", "ميكرونيزيا", "Micronesia", "691", "🇫🇲", 7),
        new("MD", "مولدوفا", "Moldova", "373", "🇲🇩", 8),
        new("MC", "موناكو", "Monaco", "377", "🇲🇨", 8),
        new("MN", "منغوليا", "Mongolia", "976", "🇲🇳", 8),
        new("ME", "الجبل الأسود", "Montenegro", "382", "🇲🇪", 8),
        new("MS", "مونتسرات", "Montserrat", "1664", "🇲🇸", 7),
        new("MA", "المغرب", "Morocco", "212", "🇲🇦", 9),
        new("MZ", "موزمبيق", "Mozambique", "258", "🇲🇿", 9),
        new("MM", "ميانمار", "Myanmar", "95", "🇲🇲", 9),
        new("NA", "ناميبيا", "Namibia", "264", "🇳🇦", 9),
        new("NR", "ناورو", "Nauru", "674", "🇳🇷", 7),
        new("NP", "نيبال", "Nepal", "977", "🇳🇵", 10),
        new("NL", "هولندا", "Netherlands", "31", "🇳🇱", 9),
        new("NC", "كاليدونيا الجديدة", "New Caledonia", "687", "🇳🇨", 6),
        new("NZ", "نيوزيلندا", "New Zealand", "64", "🇳🇿", 9),
        new("NI", "نيكاراغوا", "Nicaragua", "505", "🇳🇮", 8),
        new("NE", "النيجر", "Niger", "227", "🇳🇪", 8),
        new("NG", "نيجيريا", "Nigeria", "234", "🇳🇬", 10),
        new("NU", "نيوي", "Niue", "683", "🇳🇺", 4),
        new("KP", "كوريا الشمالية", "North Korea", "850", "🇰🇵", 10),
        new("MK", "مقدونيا الشمالية", "North Macedonia", "389", "🇲🇰", 8),
        new("NO", "النرويج", "Norway", "47", "🇳🇴", 8),
        new("OM", "عُمان", "Oman", "968", "🇴🇲", 8),
        new("PK", "باكستان", "Pakistan", "92", "🇵🇰", 10),
        new("PW", "بالاو", "Palau", "680", "🇵🇼", 7),
        new("PS", "فلسطين", "Palestine", "970", "🇵🇸", 9),
        new("PA", "بنما", "Panama", "507", "🇵🇦", 8),
        new("PG", "بابوا غينيا الجديدة", "Papua New Guinea", "675", "🇵🇬", 8),
        new("PY", "باراغواي", "Paraguay", "595", "🇵🇾", 9),
        new("PE", "بيرو", "Peru", "51", "🇵🇪", 9),
        new("PH", "الفلبين", "Philippines", "63", "🇵🇭", 10),
        new("PL", "بولندا", "Poland", "48", "🇵🇱", 9),
        new("PT", "البرتغال", "Portugal", "351", "🇵🇹", 9),
        new("PR", "بورتوريكو", "Puerto Rico", "1787", "🇵🇷", 7),
        new("QA", "قطر", "Qatar", "974", "🇶🇦", 8),
        new("RE", "لا ريونيون", "Réunion", "262", "🇷🇪", 9),
        new("RO", "رومانيا", "Romania", "40", "🇷🇴", 9),
        new("RU", "روسيا", "Russia", "7", "🇷🇺", 10),
        new("RW", "رواندا", "Rwanda", "250", "🇷🇼", 9),
        new("BL", "سان بارتيلمي", "Saint Barthélemy", "590", "🇧🇱", 9),
        new("SH", "سانت هيلينا", "Saint Helena", "290", "🇸🇭", 4),
        new("KN", "سانت كيتس ونيفيس", "Saint Kitts and Nevis", "1869", "🇰🇳", 7),
        new("LC", "سانت لوسيا", "Saint Lucia", "1758", "🇱🇨", 7),
        new("MF", "سانت مارتن", "Saint Martin", "590", "🇲🇫", 9),
        new("PM", "سان بيير وميكلون", "Saint Pierre and Miquelon", "508", "🇵🇲", 6),
        new("VC", "سانت فينسنت", "Saint Vincent", "1784", "🇻🇨", 7),
        new("WS", "ساموا", "Samoa", "685", "🇼🇸", 7),
        new("SM", "سان مارينو", "San Marino", "378", "🇸🇲", 10),
        new("ST", "ساو تومي", "São Tomé and Príncipe", "239", "🇸🇹", 7),
        new("SA", "السعودية", "Saudi Arabia", "966", "🇸🇦", 9),
        new("SN", "السنغال", "Senegal", "221", "🇸🇳", 9),
        new("RS", "صربيا", "Serbia", "381", "🇷🇸", 9),
        new("SC", "سيشل", "Seychelles", "248", "🇸🇨", 7),
        new("SL", "سيراليون", "Sierra Leone", "232", "🇸🇱", 8),
        new("SG", "سنغافورة", "Singapore", "65", "🇸🇬", 8),
        new("SX", "سينت مارتن", "Sint Maarten", "1721", "🇸🇽", 7),
        new("SK", "سلوفاكيا", "Slovakia", "421", "🇸🇰", 9),
        new("SI", "سلوفينيا", "Slovenia", "386", "🇸🇮", 8),
        new("SB", "جزر سليمان", "Solomon Islands", "677", "🇸🇧", 5),
        new("SO", "الصومال", "Somalia", "252", "🇸🇴", 8),
        new("ZA", "جنوب أفريقيا", "South Africa", "27", "🇿🇦", 9),
        new("KR", "كوريا الجنوبية", "South Korea", "82", "🇰🇷", 10),
        new("SS", "جنوب السودان", "South Sudan", "211", "🇸🇸", 9),
        new("ES", "إسبانيا", "Spain", "34", "🇪🇸", 9),
        new("LK", "سريلانكا", "Sri Lanka", "94", "🇱🇰", 9),
        new("SD", "السودان", "Sudan", "249", "🇸🇩", 9),
        new("SR", "سورينام", "Suriname", "597", "🇸🇷", 7),
        new("SE", "السويد", "Sweden", "46", "🇸🇪", 9),
        new("CH", "سويسرا", "Switzerland", "41", "🇨🇭", 9),
        new("SY", "سوريا", "Syria", "963", "🇸🇾", 9),
        new("TW", "تايوان", "Taiwan", "886", "🇹🇼", 9),
        new("TJ", "طاجيكستان", "Tajikistan", "992", "🇹🇯", 9),
        new("TZ", "تنزانيا", "Tanzania", "255", "🇹🇿", 9),
        new("TH", "تايلاند", "Thailand", "66", "🇹🇭", 9),
        new("TL", "تيمور الشرقية", "Timor-Leste", "670", "🇹🇱", 8),
        new("TG", "توغو", "Togo", "228", "🇹🇬", 8),
        new("TK", "توكيلاو", "Tokelau", "690", "🇹🇰", 4),
        new("TO", "تونغا", "Tonga", "676", "🇹🇴", 5),
        new("TT", "ترينيداد وتوباغو", "Trinidad and Tobago", "1868", "🇹🇹", 7),
        new("TN", "تونس", "Tunisia", "216", "🇹🇳", 8),
        new("TR", "تركيا", "Turkey", "90", "🇹🇷", 10),
        new("TM", "تركمانستان", "Turkmenistan", "993", "🇹🇲", 8),
        new("TC", "جزر توركس وكايكوس", "Turks and Caicos", "1649", "🇹🇨", 7),
        new("TV", "توفالو", "Tuvalu", "688", "🇹🇻", 5),
        new("UG", "أوغندا", "Uganda", "256", "🇺🇬", 9),
        new("UA", "أوكرانيا", "Ukraine", "380", "🇺🇦", 9),
        new("AE", "الإمارات", "UAE", "971", "🇦🇪", 9),
        new("GB", "بريطانيا", "United Kingdom", "44", "🇬🇧", 10),
        new("US", "الولايات المتحدة", "United States", "1", "🇺🇸", 10),
        new("UY", "الأوروغواي", "Uruguay", "598", "🇺🇾", 8),
        new("UZ", "أوزبكستان", "Uzbekistan", "998", "🇺🇿", 9),
        new("VU", "فانواتو", "Vanuatu", "678", "🇻🇺", 7),
        new("VA", "الفاتيكان", "Vatican City", "379", "🇻🇦", 10),
        new("VE", "فنزويلا", "Venezuela", "58", "🇻🇪", 10),
        new("VN", "فيتنام", "Vietnam", "84", "🇻🇳", 9),
        new("VI", "جزر العذراء الأمريكية", "US Virgin Islands", "1340", "🇻🇮", 7),
        new("WF", "واليس وفوتونا", "Wallis and Futuna", "681", "🇼🇫", 6),
        new("YE", "اليمن", "Yemen", "967", "🇾🇪", 9),
        new("ZM", "زامبيا", "Zambia", "260", "🇿🇲", 9),
        new("ZW", "زيمبابوي", "Zimbabwe", "263", "🇿🇼", 9),
    };

    private static readonly Dictionary<string, PhoneCountry> ByCode =
        Countries.ToDictionary(c => c.Code, StringComparer.OrdinalIgnoreCase);

    // Several countries share a dial code (+1, +7, ...): the first one listed wins,
    // the guest can still pick another country from the list.
    private static readonly Dictionary<string, PhoneCountry> ByDial =
        Countries.GroupBy(c => c.Dial).ToDictionary(g => g.Key, g => g.First());

    private static readonly int MaxDialLength = Countries.Max(c => c.Dial.Length);

    public static PhoneCountry DefaultCountry => ByCode[DefaultCountryCode];

    public static PhoneCountry? FindCountry(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        return ByCode.TryGetValue(code.Trim(), out var country) ? country : null;
    }

    public static PhoneParseResult Parse(string? raw, string? countryCode)
    {
        var country = FindCountry(countryCode) ?? DefaultCountry;
        var text = StripBidiMarks(NormalizeDigits(raw ?? string.Empty)).Trim();

        if (text.Length == 0) return Build(country, string.Empty, false, "empty", string.Empty, true, false);

        string digits;
        var detected = false;
        if (text.StartsWith('+') || text.StartsWith("00", StringComparison.Ordinal))
        {
            var rest = DigitsOnly(text[(text.StartsWith('+') ? 1 : 2)..]);
            var match = MatchDialPrefix(rest);
            if (match is null)
            {
                return Build(country, string.Empty, false, "unknown_country", "Recognizing country...", false, false);
            }

            country = match;
            detected = true;
            digits = rest[match.Dial.Length..];
        }
        else
        {
            digits = DigitsOnly(text);
        }

        var hadLeadingZero = digits.StartsWith('0');
        var national = digits.TrimStart('0');
        if (national.Length == 0) return Build(country, string.Empty, detected, "empty", string.Empty, true, false);

        var expected = country.Length;
        if (expected == 0) return Build(country, national, detected, "info", country.NameAr, true, true);

        if (national.Length == expected)
        {
            var note = hadLeadingZero ? " • Leading zero will be ignored" : string.Empty;
            return Build(country, national, detected, "valid", $"✓ Valid number • {country.NameAr}{note}", true, true);
        }

        return national.Length < expected
            ? Build(country, national, detected, "incomplete", $"{national.Length} / {expected} digits", false, true)
            : Build(country, national, detected, "too_long", $"The number is longer than expected ({expected} digits)", false, true);
    }

    public static string NormalizeDigits(string value)
    {
        var sb = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            if (ch >= '٠' && ch <= '٩') sb.Append((char)('0' + (ch - '٠')));
            else if (ch >= '۰' && ch <= '۹') sb.Append((char)('0' + (ch - '۰')));
            else sb.Append(ch);
        }
        return sb.ToString();
    }

    private static PhoneParseResult Build(PhoneCountry country, string national, bool detected, string status, string message, bool valid, bool hasNumber)
    {
        return new PhoneParseResult(
            Country: country.Code,
            Dial: country.Dial,
            Flag: country.Flag,
            CountryName: country.NameAr,
            National: national,
            Display: FormatGroups(national),
            E164: hasNumber ? "+" + country.Dial + national : string.Empty,
            ExpectedLength: country.Length,
            Status: status,
            Message: message,
            Valid: valid,
            CountryDetected: detected);
    }

    private static PhoneCountry? MatchDialPrefix(string digits)
    {
        for (var len = Math.Min(MaxDialLength, digits.Length); len >= 1; len--)
        {
            if (ByDial.TryGetValue(digits[..len], out var country)) return country;
        }
        return null;
    }

    private static string FormatGroups(string digits)
    {
        if (digits.Length <= 3) return digits;
        var sb = new StringBuilder(digits.Length + digits.Length / 3);
        for (var i = 0; i < digits.Length; i++)
        {
            if (i > 0 && i % 3 == 0) sb.Append(' ');
            sb.Append(digits[i]);
        }
        return sb.ToString();
    }

    private static string DigitsOnly(string value) => new(value.Where(char.IsAsciiDigit).ToArray());

    private static string StripBidiMarks(string value) => value.Replace("‎", "").Replace("‏", "").Replace("؜", "");
}
