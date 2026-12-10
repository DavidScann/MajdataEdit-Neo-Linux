using System;
using System.Threading.Tasks;

namespace MajdataEdit_Neo.Models;

internal sealed class ChartAnalysisRunner
{
    private bool _running;
    private bool _pending;

    public async Task RunAsync(Func<Task> analyze)
    {
        _pending = true;
        if (_running) return;

        _running = true;
        try
        {
            while (_pending)
            {
                _pending = false;
                await analyze();
            }
        }
        finally
        {
            _running = false;
        }
    }
}
