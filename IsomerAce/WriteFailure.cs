using System.Runtime.ExceptionServices;

namespace IsomerAce;

/// <summary>
/// The failure of what is written to (a stream that is gone, a row that is refused), kept for the output that
/// ends the call. A source's reporter can wrap it as the failure of a column or a member, which it is not: the
/// output throws the failure itself.
/// </summary>
internal struct WriteFailure
{
    private ExceptionDispatchInfo? _failure;

    /// <summary>Keeps <paramref name="error"/>, which is about to be thrown.</summary>
    public void Keep(Exception error) => _failure = ExceptionDispatchInfo.Capture(error);

    /// <summary>Throws the failure that was kept where <paramref name="error"/> wraps it, and nothing where it is another.</summary>
    public void RethrowIfWrapped(Exception error)
    {
        if (_failure == null)
        {
            return;
        }

        for (Exception? inner = error.InnerException; inner != null; inner = inner.InnerException)
        {
            if (ReferenceEquals(inner, _failure.SourceException))
            {
                _failure.Throw();
            }
        }
    }
}
