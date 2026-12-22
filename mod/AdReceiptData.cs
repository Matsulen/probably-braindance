using System;
using System.Globalization;

namespace BraindanceExpansion
{
    // This is the item document format, not the ledger or a source of truth for any payout.
    internal readonly struct AdReceiptData
    {
        internal long Amount { get; }
        internal int Transactions { get; }
        internal bool IsRental { get; }
        private AdReceiptData(long amount, int transactions, bool isRental) { Amount = amount; Transactions = transactions; IsRental = isRental; }

        internal static AdReceiptData? Create(long amount, int transactions, bool isRental = false) =>
            transactions > 0 && amount >= transactions &&
            amount <= (long)int.MaxValue * transactions
                ? new AdReceiptData(amount, transactions, isRental) : (AdReceiptData?)null;

        internal string Encode() => string.Join("|", IsRental ? "rent1" : "1", Amount.ToString(CultureInfo.InvariantCulture),
            Transactions.ToString(CultureInfo.InvariantCulture));

        internal static AdReceiptData? Read(string? document)
        {
            if (string.IsNullOrEmpty(document) || document.Length > 36) return null;
            var fields = document.Split('|');
            if (fields.Length != 3 || (fields[0] != "1" && fields[0] != "rent1") ||
                !long.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out long amount) ||
                !int.TryParse(fields[2], NumberStyles.None, CultureInfo.InvariantCulture, out int count)) return null;
            return Create(amount, count, isRental: fields[0] == "rent1");
        }
    }
}
