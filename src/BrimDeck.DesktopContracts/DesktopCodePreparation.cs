using System.Reflection;
using System.Runtime.CompilerServices;

namespace BrimDeck.DesktopContracts;

public static class DesktopCodePreparation
{
    public static void Prepare(IEnumerable<Type> types, CancellationToken stop)
    {
        const BindingFlags members = BindingFlags.Instance | BindingFlags.Static |
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        foreach (var type in types)
        {
            if (stop.IsCancellationRequested) return;
            if (type.ContainsGenericParameters) continue;
            foreach (var method in type.GetMethods(members)) PrepareMethod(method);
            foreach (var constructor in type.GetConstructors(members)) PrepareMethod(constructor);
            Prepare(type.GetNestedTypes(members), stop);
        }
        void PrepareMethod(MethodBase method)
        {
            if (stop.IsCancellationRequested || method.IsAbstract || method.ContainsGenericParameters || method.GetMethodBody() is null) return;
            try { RuntimeHelpers.PrepareMethod(method.MethodHandle); }
            catch (Exception error) when (error is not OutOfMemoryException) { System.Diagnostics.Debug.WriteLine(error); }
        }
    }
}
