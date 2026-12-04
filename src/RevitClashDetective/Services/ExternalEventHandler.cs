using System;
using System.Threading;
using Autodesk.Revit.UI;

namespace RevitClashDetective.Services;

internal sealed class ExternalEventHandler : IExternalEventHandler {
    private Action _callback;

    public ExternalEventRequest Request(ExternalEvent externalEvent, Action callback) {
        if(Interlocked.CompareExchange(ref _callback, callback, null) is not null) {
            return ExternalEventRequest.Pending;
        }

        try {
            var result = externalEvent.Raise();
            if(result == ExternalEventRequest.Accepted) {
                return result;
            }
            Interlocked.CompareExchange(ref _callback, null, callback);
            return result;
        } catch {
            Interlocked.CompareExchange(ref _callback, null, callback);
            throw;
        }
    }

    public void Clear() {
        Interlocked.Exchange(ref _callback, null);
    }

    public void Execute(UIApplication app) {
        Interlocked.Exchange(ref _callback, null)?.Invoke();
    }

    public string GetName() {
        return nameof(RevitClashDetective);
    }
}
