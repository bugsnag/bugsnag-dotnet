using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Bugsnag.Payload;
using Xunit;

namespace Bugsnag.Tests.Payload
{
  public class ExceptionTests
  {
    /// <summary>
    /// The inner exception of an exception can only be set by the constructor, so the only way to
    /// build a chain which contains a cycle is to set the backing field directly.
    /// </summary>
    private static void SetInnerException(System.Exception exception, System.Exception innerException)
    {
      var field = typeof(System.Exception).GetField("_innerException", BindingFlags.Instance | BindingFlags.NonPublic);

      Assert.NotNull(field);
      field.SetValue(exception, innerException);
    }

    [Fact]
    public void CorrectNumberOfExceptions()
    {
      var exception = new System.Exception("oh noes!");

      var exceptions = new Exceptions(exception, 5);

      Assert.Single(exceptions);
    }

    public class InnerExceptions
    {
      Exception[] exceptions;

      public InnerExceptions()
      {
        try
        {
          try
          {
            throw new System.Exception("inner");
          }
          catch (System.Exception ex1)
          {
            throw new System.Exception("outer", ex1);
          }
        }
        catch (System.Exception exception)
        {
          exceptions = new Exceptions(exception, 0).ToArray();
        }
      }

      [Fact]
      public void IncludesAllExceptions()
      {
        Assert.Equal(2, exceptions.Count());
      }

      [Fact]
      public void OuterExceptionIsFirst()
      {
        Assert.Equal("outer", exceptions.First().ErrorMessage);
      }
    }

    public class AggregateExceptions
    {
      Exception[] exceptions;

      public AggregateExceptions()
      {
        Exceptions exceptions = null;
        var exceptionsToThrow = new[] { new System.Exception(), new System.DllNotFoundException() };
        var tasks = exceptionsToThrow.Select(e => Task.Run(() => { throw e; })).ToArray();

        try
        {
          Task.WaitAll(tasks);
        }
        catch (System.Exception exception)
        {
          exceptions = new Exceptions(exception, 0);
        }

        this.exceptions = exceptions.ToArray();
      }

      [Fact]
      public void ContainsDllNotFoundException()
      {
        Assert.Contains(exceptions, exception => exception.ErrorClass == "System.DllNotFoundException");
      }

      [Fact]
      public void ContainsException()
      {
        Assert.Contains(exceptions, exception => exception.ErrorClass == "System.Exception");
      }

      [Fact]
      public void AggregateExceptionIsFirst()
      {
        var firstException = exceptions.First();
        Assert.Equal("System.AggregateException", firstException.ErrorClass);
      }
    }

    public class SelfReferencingException
    {
      private readonly System.Exception exception;

      public SelfReferencingException()
      {
        exception = new System.Exception("self");
        SetInnerException(exception, exception);
      }

      [Fact]
      public void IncludesTheExceptionOnce()
      {
        var exceptions = new Exceptions(exception, 0).ToArray();

        Assert.Single(exceptions);
        Assert.Equal("self", exceptions.First().ErrorMessage);
      }
    }

    public class CyclicInnerExceptions
    {
      private readonly System.Exception outer;
      private readonly System.Exception inner;

      public CyclicInnerExceptions()
      {
        inner = new System.Exception("inner");
        outer = new System.Exception("outer", inner);
        SetInnerException(inner, outer);
      }

      [Fact]
      public void IncludesEachExceptionOnce()
      {
        var exceptions = new Exceptions(outer, 0).ToArray();

        Assert.Equal(new[] { "outer", "inner" }, exceptions.Select(e => e.ErrorMessage));
      }

      [Fact]
      public void RetainsTheOriginalExceptions()
      {
        var exceptions = new Exceptions(outer, 0).ToArray();

        Assert.Same(outer, exceptions.First().OriginalException);
        Assert.Same(inner, exceptions.Last().OriginalException);
      }

      [Fact]
      public void CanBeEnumeratedMoreThanOnce()
      {
        var exceptions = new Exceptions(outer, 0);

        Assert.Equal(2, exceptions.Count());
        Assert.Equal(2, exceptions.Count());
      }
    }

    public class CyclicAggregateExceptions
    {
      private readonly System.Exception aggregate;
      private readonly System.Exception first;
      private readonly System.Exception second;

      public CyclicAggregateExceptions()
      {
        first = new System.Exception("first");
        second = new System.Exception("second");
        aggregate = new System.AggregateException(first, second);
        SetInnerException(first, aggregate);
      }

      [Fact]
      public void IncludesEachExceptionOnce()
      {
        var exceptions = new Exceptions(aggregate, 0).ToArray();

        Assert.Equal(new[] { aggregate, first, second }, exceptions.Select(e => e.OriginalException));
      }
    }

    public class SharedInnerExceptions
    {
      private readonly System.Exception aggregate;
      private readonly System.Exception first;
      private readonly System.Exception second;
      private readonly System.Exception shared;

      public SharedInnerExceptions()
      {
        shared = new System.Exception("shared");
        first = new System.Exception("first", shared);
        second = new System.Exception("second", shared);
        aggregate = new System.AggregateException(first, second);
      }

      [Fact]
      public void IncludesTheSharedExceptionOnce()
      {
        var exceptions = new Exceptions(aggregate, 0).ToArray();

        Assert.Equal(new[] { aggregate, first, shared, second }, exceptions.Select(e => e.OriginalException));
      }
    }

    public class ExceptionsWhichOverrideEquality
    {
      private class AlwaysEqualException : System.Exception
      {
        public AlwaysEqualException(string message) : base(message)
        {
        }

        public override bool Equals(object obj)
        {
          return obj is AlwaysEqualException;
        }

        public override int GetHashCode()
        {
          return 1;
        }
      }

      [Fact]
      public void AreComparedByReference()
      {
        var inner = new AlwaysEqualException("inner");
        var outer = new AlwaysEqualException("outer");
        SetInnerException(outer, inner);

        var exceptions = new Exceptions(outer, 0).ToArray();

        Assert.Equal(new[] { "outer", "inner" }, exceptions.Select(e => e.ErrorMessage));
      }
    }
  }
}
