using System;
using System.Text.RegularExpressions;

namespace RaccoonWarehouse.Domain.Settings
{
    public enum BusinessActivity
    {
        Pharmacy = 0,
        Wholesale = 1,
        Supermarket = 2,
        DrugWarehouse = 3
    }

    /// <summary>Layout and discount rule of the purchase invoice screen.</summary>
    public enum PurchaseFormStyle
    {
        /// <summary>Bonus (%) column; a "%" line discount is the equivalent discount, gross / (1 + p/100).</summary>
        Pharmacy = 0,

        /// <summary>Free quantity, price, discount; a "%" line discount is a direct percentage of the line.</summary>
        Wholesale = 1
    }

    /// <summary>
    /// The kind of business this database serves. Loaded once at startup, before the login window.
    /// Screens ask this class about a term or a feature; they never branch on the activity themselves.
    /// With nothing saved the profile is Pharmacy and every text stays exactly as it was.
    /// </summary>
    public static class BusinessProfile
    {
        public const string ActivityKey = "Business.ActivityType";
        public const string CashierTermKey = "Business.CashierTerm";
        public const string PurchaseFormKey = "Purchases.FormStyle";
        public const string PharmacyCashierTerm = "صيدلي";
        public const string GenericCashierTerm = "كاشير";

        // The masculine seller word with any prefix (ال، لل، وال). The look-ahead keeps
        // "صيدلية", "صيدلانية" and "الصيدليات" untouched.
        private static readonly Regex ArabicCashier = new(
            @"صيدل(?:ان)?ي(?![\u0621-\u064A])", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex EnglishCashier = new(
            @"(?<![A-Za-z])[Pp]harmacist(?=s?(?![A-Za-z]))", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        // The plural with any prefix: "الصيادلة", "للصيادلة".
        private static readonly Regex ArabicCashierPlural = new(
            @"صيادلة(?![\u0621-\u064A])", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        public static BusinessActivity Activity { get; private set; } = BusinessActivity.Pharmacy;

        /// <summary>The word shown for the person who sells, without the definite article.</summary>
        public static string CashierTerm { get; private set; } = PharmacyCashierTerm;

        public static bool ReplacesCashierTerm { get; private set; }

        /// <summary>The purchase invoice form in use. Screens read this; they never look at the activity.</summary>
        public static PurchaseFormStyle PurchaseForm { get; private set; } = PurchaseFormStyle.Pharmacy;

        /// <summary>True when the form was chosen in the settings instead of following the activity.</summary>
        public static bool PurchaseFormIsCustom { get; private set; }

        public static PurchaseFormStyle DefaultPurchaseForm(BusinessActivity activity)
            => activity is BusinessActivity.Wholesale or BusinessActivity.Supermarket
                ? PurchaseFormStyle.Wholesale
                : PurchaseFormStyle.Pharmacy;

        /// <summary>Empty or unknown text means: follow the activity. Call it after Load.</summary>
        public static void LoadPurchaseForm(string? savedValue)
        {
            PurchaseFormIsCustom = TryParsePurchaseForm(savedValue, out var parsed);
            PurchaseForm = PurchaseFormIsCustom ? parsed : DefaultPurchaseForm(Activity);
        }

        public static bool TryParsePurchaseForm(string? value, out PurchaseFormStyle style)
        {
            style = PurchaseFormStyle.Pharmacy;
            return !string.IsNullOrWhiteSpace(value)
                && Enum.TryParse(value.Trim(), ignoreCase: true, out style)
                && Enum.IsDefined(style);
        }

        /// <summary>Plural of the seller word, without the definite article: كاشيرات، بائعين.</summary>
        public static string CashierPluralTerm { get; private set; } = "صيادلة";

        public static string PluralOf(string cashierTerm) => cashierTerm switch
        {
            PharmacyCashierTerm => "صيادلة",
            GenericCashierTerm => "كاشيرات",
            _ => cashierTerm + "ين"
        };

        public static string DefaultProductCategoryName =>
            Activity is BusinessActivity.Pharmacy or BusinessActivity.DrugWarehouse ? "مواد الصيدلية" : "أصناف عامة";

        /// <summary>The short "add product" form (one ready unit) is for pharmacies; other activities fill the full card and choose the unit.</summary>
        public static bool OffersQuickProductAdd => Activity == BusinessActivity.Pharmacy;

        /// <summary>Doctor, pharmacy and drug-warehouse accounts are offered only in medical activities.</summary>
        public static bool OffersMedicalParties =>
            Activity is BusinessActivity.Pharmacy or BusinessActivity.DrugWarehouse;

        /// <summary>Insurance (companies, claims, insurance sales at the POS) is offered to pharmacies only.</summary>
        public static bool OffersInsurance => Activity == BusinessActivity.Pharmacy;

        /// <summary>Partial sale (selling a pack in pieces or strips: product card fields, decimal quantity at the POS) is offered to pharmacies only.</summary>
        public static bool OffersPartialSale => Activity == BusinessActivity.Pharmacy;

        /// <summary>False for an account type that this activity does not offer in lists and filters.</summary>
        public static bool IsRoleOffered(RaccoonWarehouse.Domain.Enums.UserRole role)
            => OffersMedicalParties
               || role is not (RaccoonWarehouse.Domain.Enums.UserRole.Doctor
                   or RaccoonWarehouse.Domain.Enums.UserRole.Pharmacy
                   or RaccoonWarehouse.Domain.Enums.UserRole.PharmaceuticalWarehouse);

        public static string DefaultCashierTerm(BusinessActivity activity)
            => activity == BusinessActivity.Pharmacy ? PharmacyCashierTerm : GenericCashierTerm;

        public static void Load(BusinessActivity activity, string? customCashierTerm)
        {
            var term = NormalizeCashierTerm(customCashierTerm);
            Activity = activity;
            CashierTerm = term.Length > 0 ? term : DefaultCashierTerm(activity);
            CashierPluralTerm = PluralOf(CashierTerm);
            ReplacesCashierTerm = !string.Equals(CashierTerm, PharmacyCashierTerm, StringComparison.Ordinal);
            if (!PurchaseFormIsCustom)
                PurchaseForm = DefaultPurchaseForm(activity);
        }

        public static string NormalizeCashierTerm(string? value)
        {
            var term = (value ?? string.Empty).Trim();
            if (term.Length > 3 && term.StartsWith("ال", StringComparison.Ordinal))
                term = term.Substring(2);
            return term;
        }

        /// <summary>Empty is valid (use the default). Otherwise one Arabic word, 20 letters at most.</summary>
        public static bool IsValidCashierTerm(string? value)
        {
            var term = NormalizeCashierTerm(value);
            if (term.Length == 0)
                return true;
            if (term.Length > 20)
                return false;
            foreach (var ch in term)
            {
                if (ch < '\u0621' || ch > '\u064A')
                    return false;
            }
            return true;
        }

        public static string ApplyTerms(string? text)
        {
            if (string.IsNullOrEmpty(text))
                return text ?? string.Empty;
            if (!ReplacesCashierTerm)
                return text;

            var result = text;
            if (result.Contains("صيادل", StringComparison.Ordinal))
                result = ArabicCashierPlural.Replace(result, CashierPluralTerm);
            if (result.Contains("صيدل", StringComparison.Ordinal))
                result = ArabicCashier.Replace(result, CashierTerm);
            if (result.Contains("harmacist", StringComparison.Ordinal))
                result = EnglishCashier.Replace(result, m => m.Value[0] == 'P' ? "Cashier" : "cashier");
            return result;
        }
    }
}
