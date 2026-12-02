using System.Diagnostics;
using System.Globalization;

namespace ECommerceDatabase.Timing;

public static class Chronometer
{
    public static (T Result, TimeSpan Elapsed) Measure<T>(Func<T> action)
    {
        var start = Stopwatch.GetTimestamp();
        var result = action();
        return (result, Stopwatch.GetElapsedTime(start));
    }

    public static TimeSpan Measure(Action action)
    {
        var start = Stopwatch.GetTimestamp();
        action();
        return Stopwatch.GetElapsedTime(start);
    }

    // Tempo médio de várias execuções, para reduzir o ruído em operações muito rápidas.
    // A primeira execução é só de aquecimento (JIT, cache) e não entra na média.
    public static (T Result, TimeSpan Average) MeasureAverage<T>(Func<T> action, int repetitions)
    {
        var result = action();
        var start = Stopwatch.GetTimestamp();

        for (var i = 0; i < repetitions; i++)
            result = action();

        return (result, Stopwatch.GetElapsedTime(start) / repetitions);
    }

    // Sempre em milissegundos, para facilitar a comparação entre os tempos.
    public static string Format(TimeSpan elapsed)
        => string.Format(CultureInfo.GetCultureInfo("pt-BR"), "{0:N4} ms", elapsed.TotalMilliseconds);
}
