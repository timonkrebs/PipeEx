namespace PipeEx.ResultChaining;

/// <summary>
/// What a function returns that can fail: a success with a <typeparamref name="TSuccess"/>, or a failure with a <typeparamref name="TFailure"/>.
/// </summary>
/// <remarks>
/// Values of both types convert to it implicitly. Only if both types are the same, or if the type of the value is an interface, call
/// <see cref="Success"/> or <see cref="Failure"/>. <c>default</c> is a failure with the default of <typeparamref name="TFailure"/> as its value.
/// </remarks>
/// <example><code><![CDATA[
/// static Result<Order, string> Check(Order order) => order.Lines.Count > 0 ? order : "The order is empty.";
/// ]]></code></example>
public readonly struct Result<TSuccess, TFailure>
{
    private readonly TSuccess success;
    private readonly TFailure failure;

    private Result(bool isSuccess, TSuccess success, TFailure failure)
    {
        IsSuccess = isSuccess;
        this.success = success;
        this.failure = failure;
    }

    /// <summary>Whether this is a success.</summary>
    public bool IsSuccess { get; }

    /// <summary>Whether this is a failure.</summary>
    public bool IsFailure => !IsSuccess;

    /// <summary>The value of a success.</summary>
    /// <exception cref="InvalidOperationException">This is a failure.</exception>
    public TSuccess SuccessValue => IsSuccess ? success : throw new InvalidOperationException($"The result is not a success, but {this}.");

    /// <summary>The value of a failure.</summary>
    /// <exception cref="InvalidOperationException">This is a success.</exception>
    public TFailure FailureValue => IsFailure ? failure : throw new InvalidOperationException($"The result is not a failure, but {this}.");

    /// <summary>Creates a success.</summary>
    public static Result<TSuccess, TFailure> Success(TSuccess value) => new(true, value, default!);

    /// <summary>Creates a failure.</summary>
    public static Result<TSuccess, TFailure> Failure(TFailure failure) => new(false, default!, failure);

    /// <summary>Converts the value to a success.</summary>
    public static implicit operator Result<TSuccess, TFailure>(TSuccess value) => Success(value);

    /// <summary>Converts the value to a failure.</summary>
    public static implicit operator Result<TSuccess, TFailure>(TFailure failure) => Failure(failure);

    /// <summary>Calls the function that fits with the value, and returns its result.</summary>
    public TResult Match<TResult>(Func<TSuccess, TResult> onSuccess, Func<TFailure, TResult> onFailure) =>
        IsSuccess ? onSuccess(success) : onFailure(failure);

    /// <summary>Calls the action that fits with the value. Nobody would wait for an asynchronous one, so use <see cref="Match"/> for that.</summary>
    public void Switch(Action<TSuccess> onSuccess, Action<TFailure> onFailure)
    {
        if (IsSuccess) onSuccess(success);
        else onFailure(failure);
    }

    /// <summary>Shows whether this is a success and its value, for example <c>Success(5)</c>.</summary>
    public override string ToString() => IsSuccess ? $"Success({success})" : $"Failure({failure})";
}
