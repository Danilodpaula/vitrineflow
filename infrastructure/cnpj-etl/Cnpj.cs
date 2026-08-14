namespace VitrineFlow.CnpjEtl;

public static class Cnpj
{
    public static string Normalize(string? value) =>
        new((value ?? string.Empty)
            .Where(character => character is not ('.' or '/' or '-') && !char.IsWhiteSpace(character))
            .Select(char.ToUpperInvariant)
            .ToArray());

    public static bool IsValid(string? value)
    {
        var cnpj = Normalize(value);
        if (cnpj.Length != 14
            || !cnpj[..12].All(character => char.IsAsciiLetterUpper(character) || char.IsAsciiDigit(character))
            || !cnpj[12..].All(char.IsAsciiDigit)
            || cnpj.All(character => character == cnpj[0]))
        {
            return false;
        }

        return CalculateDigit(cnpj[..12]) == cnpj[12] - '0'
            && CalculateDigit(cnpj[..13]) == cnpj[13] - '0';
    }

    private static int CalculateDigit(string prefix)
    {
        ReadOnlySpan<int> weights = prefix.Length == 12
            ? [5, 4, 3, 2, 9, 8, 7, 6, 5, 4, 3, 2]
            : [6, 5, 4, 3, 2, 9, 8, 7, 6, 5, 4, 3, 2];
        var total = 0;
        for (var index = 0; index < prefix.Length; index++)
        {
            total += (prefix[index] - 48) * weights[index];
        }

        var remainder = total % 11;
        return remainder < 2 ? 0 : 11 - remainder;
    }
}
