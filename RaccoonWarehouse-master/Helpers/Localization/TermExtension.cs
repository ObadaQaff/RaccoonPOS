using System;
using System.Windows.Markup;
using RaccoonWarehouse.Domain.Settings;

namespace RaccoonWarehouse.Helpers.Localization
{
    /// <summary>
    /// XAML: Text="{loc:Term 'بدء جلسة الصيدلي'}". Shows the literal with the business wording applied.
    /// In English mode it returns the literal unchanged so the existing translator still finds its key.
    /// </summary>
    [MarkupExtensionReturnType(typeof(string))]
    public sealed class TermExtension : MarkupExtension
    {
        public TermExtension()
        {
        }

        public TermExtension(string text)
        {
            Text = text;
        }

        [ConstructorArgument("text")]
        public string Text { get; set; } = string.Empty;

        public override object ProvideValue(IServiceProvider serviceProvider)
            => UiText.IsEnglish ? Text : BusinessProfile.ApplyTerms(Text);
    }
}
