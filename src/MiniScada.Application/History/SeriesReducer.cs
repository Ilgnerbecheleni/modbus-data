using MiniScada.Application.Contracts;
using MiniScada.Domain.History;
using MiniScada.Domain.Modbus;

namespace MiniScada.Application.History;

/// <summary>
/// Resume milhões de leituras no que cabe na tela, sem guardar todas na memória. O período é dividido em
/// faixas e, de cada uma, ficam a primeira, a menor, a maior e a última leitura (algoritmo M4).
/// Assim um pico curto continua visível, o que uma média esconderia.
/// </summary>
/// <param name="breakOnSilence">
/// Interrompe a linha quando as leituras param, como com o programa fechado. Use só na gravação por
/// intervalo: na gravação por mudança, silêncio significa que o valor não mudou.
/// </param>
public sealed class SeriesReducer(DateTimeOffset from, DateTimeOffset to, int buckets, bool breakOnSilence)
{
    private const int SilenceFactor = 10;

    private readonly long _start = from.ToUnixTimeMilliseconds();
    private readonly double _width = Math.Max(1, (to - from).TotalMilliseconds / buckets);
    private readonly List<HistoryPoint> _points = [];

    private long _bucket = -1;
    private HistoryPoint? _first, _min, _max, _last, _break;

    private HistoryPoint? _previous;
    private long _previousStep;
    private long _count;
    private double _lowest = double.PositiveInfinity, _highest = double.NegativeInfinity, _sum, _weighted, _duration;

    /// <summary>As leituras devem chegar em ordem cronológica.</summary>
    public void Add(TagHistoryEntry entry)
    {
        var t = entry.Timestamp.ToUnixTimeMilliseconds();
        var value = entry.Quality is Quality.Good ? entry.ScaledValue : null;

        if (_previous is { V: { } held } previous)
        {
            var step = t - previous.T;
            if (breakOnSilence && _previousStep > 0 && step > SilenceFactor * Math.Max(_previousStep, 1000))
            {
                Plot(new(previous.T + 1, null));
            }
            else
            {
                _weighted += held * step;
                _duration += step;
            }
            _previousStep = step;
        }

        var point = new HistoryPoint(t, value);
        Plot(point);
        _previous = point;
        if (value is not { } v) return;
        _count++;
        _sum += v;
        _lowest = Math.Min(_lowest, v);
        _highest = Math.Max(_highest, v);
    }

    public HistorySeries ToSeries(Guid tagId)
    {
        Flush();
        var stats = _count == 0 ? null : new HistoryStats(_count, _lowest, _highest, _duration > 0 ? _weighted / _duration : _sum / _count);
        return new(tagId, [.. _points], stats);
    }

    private void Plot(HistoryPoint point)
    {
        var bucket = (long)((point.T - _start) / _width);
        if (bucket != _bucket)
        {
            Flush();
            _bucket = bucket;
        }
        if (point.V is null)
        {
            _break ??= point;
            return;
        }
        _first ??= point;
        if (_min is null || point.V < _min.V) _min = point;
        if (_max is null || point.V > _max.V) _max = point;
        _last = point;
    }

    private void Flush()
    {
        HistoryPoint?[] kept = [_first, _min, _max, _last, _break];
        // OfType descarta os nulos; Distinct, a leitura que é ao mesmo tempo a primeira e a menor, por exemplo.
        _points.AddRange(kept.OfType<HistoryPoint>().Distinct().OrderBy(p => p.T));
        _first = _min = _max = _last = _break = null;
    }
}
