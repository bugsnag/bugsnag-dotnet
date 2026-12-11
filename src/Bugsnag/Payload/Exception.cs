using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Bugsnag.Payload
{
  /// <summary>
  /// Represents a set of Bugsnag payload exceptions that are generated from a single exception by resolving
  /// the inner exceptions present.
  /// </summary>
  public class Exceptions : IEnumerable<Exception>
  {
    private readonly System.Exception _originalException;
    private readonly int _sourceCodeLineCount;
    private readonly IEnumerable<Exception> _exceptions;

    public Exceptions(System.Exception exception, int sourceCodeLineCount)
    {
      _originalException = exception;
      _sourceCodeLineCount = sourceCodeLineCount;
      _exceptions = FlattenAndReverseExceptionTree(exception).Select(e => new Exception(e));
    }

    public IEnumerator<Exception> GetEnumerator()
    {
      return _exceptions.GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
      return GetEnumerator();
    }

    private static IEnumerable<System.Exception> FlattenAndReverseExceptionTree(System.Exception ex)
    {
      // The set of visited exceptions is created here, rather than by the caller, so that each
      // enumeration of the returned sequence starts afresh.
      var visited = new HashSet<System.Exception>(ExceptionReferenceComparer.Instance);

      foreach (var item in FlattenAndReverseExceptionTree(ex, visited))
      {
        yield return item;
      }
    }

    private static IEnumerable<System.Exception> FlattenAndReverseExceptionTree(System.Exception ex, HashSet<System.Exception> visited)
    {
      // An exception tree can contain cycles (for example an exception whose inner exception chain
      // leads back to itself) or the same exception in more than one branch. Without this check the
      // traversal would never terminate, so each exception is only visited once, by reference.
      if (ex == null || !visited.Add(ex)) yield break;

      yield return ex;

      switch (ex)
      {
        case ReflectionTypeLoadException typeLoadException:
          foreach (var exception in typeLoadException.LoaderExceptions)
          {
            foreach (var item in FlattenAndReverseExceptionTree(exception, visited))
            {
              yield return item;
            }
          }
          break;
        case System.AggregateException aggregateException:
          foreach (var exception in aggregateException.InnerExceptions)
          {
            foreach (var item in FlattenAndReverseExceptionTree(exception, visited))
            {
              yield return item;
            }
          }
          break;
        default:
          foreach (var item in FlattenAndReverseExceptionTree(ex.InnerException, visited))
          {
            yield return item;
          }
          break;
      }
    }

    /// <summary>
    /// Compares exceptions by reference identity, ignoring any overridden equality members.
    /// </summary>
    private sealed class ExceptionReferenceComparer : IEqualityComparer<System.Exception>
    {
      public static readonly ExceptionReferenceComparer Instance = new ExceptionReferenceComparer();

      private ExceptionReferenceComparer()
      {
      }

      public bool Equals(System.Exception x, System.Exception y)
      {
        return ReferenceEquals(x, y);
      }

      public int GetHashCode(System.Exception obj)
      {
        return RuntimeHelpers.GetHashCode(obj);
      }
    }
  }

  /// <summary>
  /// Represents an individual exception in the Bugsnag payload.
  /// </summary>
  public class Exception : Dictionary<string, object>
  {
    private readonly System.Exception _originalException;

    public Exception(System.Exception exception)
    {
      _originalException = exception;
      this.AddToPayload("errorClass", TypeNameHelper.GetTypeDisplayName(exception.GetType()));
      this.AddToPayload("message", exception.Message);
      this.AddToPayload("stacktrace", new StackTrace(exception).ToArray());
    }

    public IEnumerable<StackTraceLine> StackTrace { get { return this.Get("stacktrace") as IEnumerable<StackTraceLine>; } }

    public string ErrorClass { get { return this.Get("errorClass") as string; } }

    public string ErrorMessage { get { return this.Get("message") as string; } }

    public System.Exception OriginalException => _originalException;
  }
}
