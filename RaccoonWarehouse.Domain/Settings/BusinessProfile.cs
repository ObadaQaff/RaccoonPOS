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

    /// <summary>
    /// The kind of business this database serves. Loaded once at startup, before the login window.
    /// Screens ask this class about a term or a feature; they never branch on the activity themselves.
    /// With nothing saved the profile is Pharmacy and every text stays exactly as it was.
    /// </summary>
    public static class BusinessProfile
    {
        public const string ActivityKey = "Business.ActivityType";
        public const string CashierTermKey = "Business.CashierTerm";
        public const string PharmacyCashierTerm = "صيدلي";
        public const string GenericCashierTerm = "كاشير";

        // The masculine seller word with any prefix (ال، لل، وال). The look-ahead keeps
        // "صيدلية", "صيدلانية" and "الصيدليات" untouched.
        private static readonly Regex ArabicCashier = new(
            @"صيدل(?:ان)?ي(?![\u0621-\u064A])", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex EnglishCashier = new(
            @"(?<![A-Za-z])[Pp]harmacist(?=s?(?![A-Za-z]))", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        public static BusinessActivity Activity { get; private set; } = BusinessActivity.Pharmacy;

        /// <summary>The word shown for the person who sells, without the definite article.</summary>
        public static string CashierTerm { get; private set; } = PharmacyCashierTerm;

        public static bool ReplacesCashierTerm { get; private set; }

        public static string DefaultProductCategoryName =>
            Activity is BusinessActivity.Pharmacy or BusinessActivity.DrugWarehouse ? "مواد الصيدلية" : "أصناف عامة";

        public static string DefaultCashierTerm(BusinessActivity activity)
            => activity == BusinessActivity.Pharmacy ? PharmacyCashierTerm : GenericCashierTerm;

        public static void Load(BusinessActivity activity, string? customCashierTerm)
        {
            var term = NormalizeCashierTerm(customCashierTerm);
            Activity = activity;
            CashierTerm = term.Length > 0 ? term : DefaultCashierTerm(activity);
            ReplacesCashierTerm = !string.Equals(CashierTerm, PharmacyCashierTerm, StringComparison.Ordinal);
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
            if (result.Contains("صيدل", StringComparison.Ordinal))
                result = ArabicCashier.Replace(result, CashierTerm);
            if (result.Contains("harmacist", StringComparison.Ordinal))
                result = EnglishCashier.Replace(result, m => m.Value[0] == 'P' ? "Cashier" : "cashier");
            return result;
        }
    }
}
