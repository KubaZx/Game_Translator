using GameTranslatorOverlay.Core.Translation;

namespace GameTranslatorOverlay.Core.Usage;

/// <summary>
/// Liczniki problemów wykrytych przez kontrolę jakości tłumaczeń w tej sesji — same liczby,
/// bez treści tekstów. <see cref="Retries"/> to ponowienia wysłane do dostawcy.
/// </summary>
public sealed record QualityIssueSummary(long Empty, long NumbersChanged, long Untranslated, long Runaway, long Retries)
{
    public long KeysChanged { get; init; }
    public long Total => Empty + NumbersChanged + Untranslated + Runaway + KeysChanged;
}

public enum SessionLimitLevel
{
    None,
    Near,
    Exhausted,
}

public sealed record SessionLimitStatus(SessionLimitLevel Level, long Used, long? Limit)
{
    public int Percent => Limit is > 0 ? (int)Math.Min(100, Used * 100 / Limit.Value) : 0;
}

/// <summary>Thread-safe local session counters and admission budget for provider requests.</summary>
public sealed class UsageTracker
{
    private readonly Lock _budgetGate = new();
    private long _apiRequests;
    private long _apiCharacters;
    private long _completedBatches;
    private long _completedBatchCharacters;
    private long _reservedApiCharacters;
    private long? _sessionCharacterLimit;
    private long _cacheHits;
    private long _glossaryHits;
    private long _failedRequests;
    private long _qualityEmpty;
    private long _qualityNumbers;
    private long _qualityKeys;
    private long _qualityUntranslated;
    private long _qualityRunaway;
    private long _qualityRetries;
    private bool _limitWarningTaken;

    public const double LimitWarningFraction = 0.8;

    public long ApiRequests { get { lock (_budgetGate) return _apiRequests; } }
    public long ApiCharacters { get { lock (_budgetGate) return _apiCharacters; } }
    public long CompletedBatches { get { lock (_budgetGate) return _completedBatches; } }
    public long CompletedBatchCharacters { get { lock (_budgetGate) return _completedBatchCharacters; } }
    public long ReservedApiCharacters { get { lock (_budgetGate) return _reservedApiCharacters; } }
    public long CacheHits => Interlocked.Read(ref _cacheHits);
    public long GlossaryHits => Interlocked.Read(ref _glossaryHits);
    public long FailedRequests => Interlocked.Read(ref _failedRequests);

    /// <summary>Problemy jakości w wynikach pokazanych graczowi (po ewentualnym ponowieniu).</summary>
    public QualityIssueSummary QualityIssues => new(
        Interlocked.Read(ref _qualityEmpty),
        Interlocked.Read(ref _qualityNumbers),
        Interlocked.Read(ref _qualityUntranslated),
        Interlocked.Read(ref _qualityRunaway),
        Interlocked.Read(ref _qualityRetries)) { KeysChanged = Interlocked.Read(ref _qualityKeys) };

    /// <summary>Czasy etapów (OCR, dostawca, gotowy napis) w tej sesji aplikacji.</summary>
    public LatencyMonitor Latency { get; } = new();

    /// <summary>
    /// Null means unlimited. Changes apply to the next admission; already admitted
    /// requests retain their reservations and may complete even after the limit is lowered.
    /// </summary>
    public long? SessionCharacterLimit
    {
        get { lock (_budgetGate) return _sessionCharacterLimit; }
        set
        {
            lock (_budgetGate)
            {
                if (_sessionCharacterLimit != value) _limitWarningTaken = false;
                _sessionCharacterLimit = value;
            }
        }
    }

    public SessionLimitStatus LimitStatus
    {
        get
        {
            lock (_budgetGate)
            {
                return new SessionLimitStatus(LevelUnderLock(), _apiCharacters, _sessionCharacterLimit);
            }
        }
    }

    public bool TryTakeLimitWarning()
    {
        lock (_budgetGate)
        {
            if (_limitWarningTaken || LevelUnderLock() != SessionLimitLevel.Near) return false;
            _limitWarningTaken = true;
            return true;
        }
    }

    private SessionLimitLevel LevelUnderLock()
    {
        if (_sessionCharacterLimit is not { } limit) return SessionLimitLevel.None;
        if (_apiCharacters >= limit) return SessionLimitLevel.Exhausted;
        return _apiCharacters >= limit * LimitWarningFraction ? SessionLimitLevel.Near : SessionLimitLevel.None;
    }

    /// <summary>
    /// Atomically reserves a non-deduplicated chunk against completed + pending characters.
    /// Null means local denial. Complete the lease after a successful provider response;
    /// disposing it releases only the part not yet sent. Providers reporting attempts
    /// consume the budget just before each request, including rejected requests and retries.
    /// These are local counters, not a guarantee of a remote provider's billing outcome.
    /// </summary>
    public ApiRequestReservation? TryReserveApiCharacters(int characters)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(characters);
        lock (_budgetGate)
        {
            if (ExceedsLimitUnderLock(characters)) return null;
            _reservedApiCharacters += characters;
            return new ApiRequestReservation(this, characters);
        }
    }

    /// <summary>Records a completed request directly; concurrent admissions should use a reservation.</summary>
    public void RecordApiRequest(int characters)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(characters);
        lock (_budgetGate)
        {
            _apiRequests++;
            _apiCharacters += characters;
            _completedBatches++;
            _completedBatchCharacters += characters;
        }
    }

    public void RecordCacheHit() => Interlocked.Increment(ref _cacheHits);
    public void RecordGlossaryHit() => Interlocked.Increment(ref _glossaryHits);
    public void RecordFailure() => Interlocked.Increment(ref _failedRequests);

    /// <summary>Zlicza każdą flagę z <paramref name="kind"/> osobno (wynik może mieć kilka problemów).</summary>
    public void RecordQualityIssue(TranslationQualityFlags kind)
    {
        if (kind.HasFlag(TranslationQualityFlags.Empty)) Interlocked.Increment(ref _qualityEmpty);
        if (kind.HasFlag(TranslationQualityFlags.NumbersChanged)) Interlocked.Increment(ref _qualityNumbers);
        if (kind.HasFlag(TranslationQualityFlags.KeysChanged)) Interlocked.Increment(ref _qualityKeys);
        if (kind.HasFlag(TranslationQualityFlags.Untranslated)) Interlocked.Increment(ref _qualityUntranslated);
        if (kind.HasFlag(TranslationQualityFlags.Runaway)) Interlocked.Increment(ref _qualityRunaway);
    }

    public void RecordQualityRetry() => Interlocked.Increment(ref _qualityRetries);

    public bool WouldExceedSessionLimit(int additionalCharacters)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(additionalCharacters);
        lock (_budgetGate) return ExceedsLimitUnderLock(additionalCharacters);
    }

    private bool ExceedsLimitUnderLock(int characters) =>
        _sessionCharacterLimit is { } limit
        && (_apiCharacters > limit
            || _reservedApiCharacters > limit - _apiCharacters
            || characters > limit - _apiCharacters - _reservedApiCharacters);

    /// <summary>Resets completed counters, while active leases continue to reserve their full budget.</summary>
    public void Reset()
    {
        lock (_budgetGate)
        {
            _apiRequests = 0;
            _apiCharacters = 0;
            _completedBatches = 0;
            _completedBatchCharacters = 0;
            _limitWarningTaken = false;
            Interlocked.Exchange(ref _cacheHits, 0);
            Interlocked.Exchange(ref _glossaryHits, 0);
            Interlocked.Exchange(ref _failedRequests, 0);
            Interlocked.Exchange(ref _qualityEmpty, 0);
            Interlocked.Exchange(ref _qualityNumbers, 0);
            Interlocked.Exchange(ref _qualityKeys, 0);
            Interlocked.Exchange(ref _qualityUntranslated, 0);
            Interlocked.Exchange(ref _qualityRunaway, 0);
            Interlocked.Exchange(ref _qualityRetries, 0);
        }
        Latency.Reset();
    }

    /// <summary>
    /// An exactly-once local budget lease. Complete and Dispose may be called repeatedly
    /// or race; only the first terminal call changes the owner's counters.
    /// </summary>
    public sealed class ApiRequestReservation : IDisposable
    {
        private readonly UsageTracker _owner;
        private readonly int _characters;
        private int _remaining;
        private bool _reported;
        private bool _closed;

        internal ApiRequestReservation(UsageTracker owner, int characters)
        {
            _owner = owner;
            _remaining = _characters = characters;
        }

        /// <summary>One callback per chunk, shared by every retry of that chunk.</summary>
        public Action ForRequest(int characters, bool repeat = false)
        {
            var sent = repeat ? 1 : 0;
            return () => BeforeSend(characters, Interlocked.Exchange(ref sent, 1) != 0);
        }

        /// <summary>
        /// A first attempt consumes its own slice of the reservation. A repeat must fit in
        /// additional budget, even if the remaining unsent slices would cover it.
        /// </summary>
        private void BeforeSend(int characters, bool repeat)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(characters);
            lock (_owner._budgetGate)
            {
                ObjectDisposedException.ThrowIf(_closed, this);
                if (repeat)
                {
                    if (_owner.ExceedsLimitUnderLock(characters))
                        throw new TranslationException(TranslationFailureKind.QuotaExceeded, TranslationException.SessionLimitMessage);
                }
                else
                {
                    if (characters > _remaining) throw new InvalidOperationException("Przekroczono rozmiar zarezerwowanej partii.");
                    _remaining -= characters;
                    _owner._reservedApiCharacters -= characters;
                }
                _owner._apiRequests++;
                _owner._apiCharacters += characters;
                _reported = true;
            }
        }

        private void Finish(bool completed)
        {
            lock (_owner._budgetGate)
            {
                if (_closed) return;
                _closed = true;
                _owner._reservedApiCharacters -= _remaining;
                if (!completed) return;
                _owner._completedBatches++;
                _owner._completedBatchCharacters += _characters;
                // Mock and providers without attempt reporting retain completion accounting.
                if (_reported) return;
                _owner._apiRequests++;
                _owner._apiCharacters += _characters;
            }
        }

        public void Complete() => Finish(completed: true);
        public void Dispose() => Finish(completed: false);
    }
}
