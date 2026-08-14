using System.Text;

namespace VitrineFlow.CnpjEtl;

public static class CsvRowParser
{
    public static string?[] SelectFields(string line, params int[] requestedIndexes)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(requestedIndexes);
        if (requestedIndexes.Length == 0)
        {
            return Array.Empty<string?>();
        }

        if (requestedIndexes.Any(index => index < 0)
            || requestedIndexes.Distinct().Count() != requestedIndexes.Length
            || !requestedIndexes.SequenceEqual(requestedIndexes.OrderBy(index => index)))
        {
            throw new ArgumentException("Os índices devem ser únicos, não negativos e crescentes.", nameof(requestedIndexes));
        }

        var results = new string?[requestedIndexes.Length];
        var requestedPosition = 0;
        var fieldIndex = 0;
        var selected = requestedIndexes[requestedPosition] == fieldIndex;
        StringBuilder? builder = selected ? new StringBuilder() : null;
        var insideQuotes = false;

        for (var index = 0; index <= line.Length; index++)
        {
            var atEnd = index == line.Length;
            var character = atEnd ? '\0' : line[index];

            if (!atEnd && character == '"')
            {
                if (insideQuotes && index + 1 < line.Length && line[index + 1] == '"')
                {
                    builder?.Append('"');
                    index++;
                }
                else
                {
                    insideQuotes = !insideQuotes;
                }

                continue;
            }

            if ((atEnd || character == ';') && !insideQuotes)
            {
                if (selected)
                {
                    results[requestedPosition] = builder!.ToString();
                    requestedPosition++;
                    if (requestedPosition == requestedIndexes.Length)
                    {
                        return results;
                    }
                }

                fieldIndex++;
                selected = requestedIndexes[requestedPosition] == fieldIndex;
                builder = selected ? new StringBuilder() : null;
                continue;
            }

            builder?.Append(character);
        }

        if (insideQuotes)
        {
            return new string?[requestedIndexes.Length];
        }

        return results;
    }
}
