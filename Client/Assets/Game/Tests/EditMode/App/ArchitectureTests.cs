using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;

namespace Game.App.Tests
{
    [Category("App")]
    public sealed class ArchitectureTests
    {
        private static readonly Assembly App = typeof(BattlefieldReader).Assembly;
        private static readonly Assembly Rules = Assembly.Load("Game.Rules");

        [Test]
        public void PureAssembliesOnlyReferenceTheFrameworkAndApprovedCore()
        {
            foreach (var assembly in new[] { Rules, App })
            {
                var references = assembly.GetReferencedAssemblies().Select(r => r.Name).ToArray();
                Assert.That(references.Where(r => !Allowed(assembly, r)), Is.Empty, assembly.FullName);
                if (assembly == App) Assert.That(references, Does.Contain(Rules.GetName().Name));
            }
        }

        private static bool Allowed(Assembly assembly, string reference) =>
            reference == "netstandard" || reference == "mscorlib" || reference == "System" ||
            reference.StartsWith("System.", StringComparison.Ordinal) ||
            (assembly == App && reference == Rules.GetName().Name);

        [Test]
        public void PublicAppContractsDoNotExposeRules()
        {
            var leaks = App.GetExportedTypes().Where(ExposesRules).Select(t => t.FullName);
            Assert.That(leaks, Is.Empty);
        }

        // Close a test-only API over a real Rules type without giving the consumer a Rules reference.
        private interface IInvalidContract<T>
        {
            event Action<IReadOnlyList<T[]>> Changed;
        }

        [Test]
        public void GuardRejectsUnityReverseDependencyAndNestedEventLeak()
        {
            Assert.That(Allowed(App, "UnityEngine.CoreModule"), Is.False);
            Assert.That(Allowed(Rules, "UnityEditor"), Is.False);
            Assert.That(Allowed(Rules, App.GetName().Name), Is.False);
            var cell = Rules.GetType("Game.Rules.Cell", throwOnError: true);
            Assert.That(ExposesRules(typeof(IInvalidContract<>).MakeGenericType(cell)), Is.True);
            Assert.That(ExposesRules(typeof(IInvalidContract<CellPosition>)), Is.False);
        }

        private static bool ExposesRules(Type contract)
        {
            var seen = new HashSet<Type>();
            bool Forbidden(Type type)
            {
                if (type == null || !seen.Add(type)) return false;
                if (type.Assembly == Rules) return true;
                if (type.HasElementType) return Forbidden(type.GetElementType());
                if (type.IsGenericParameter) return type.GetGenericParameterConstraints().Any(Forbidden);
                return type.GetGenericArguments().Any(Forbidden);
            }

            // Public methods include property/indexer accessors, event accessors and delegate Invoke.
            if (Forbidden(contract.BaseType) || contract.GetInterfaces().Any(Forbidden) ||
                contract.GetGenericArguments().Where(t => t.IsGenericParameter).Any(Forbidden) ||
                contract.GetFields().Any(f => Forbidden(f.FieldType))) return true;

            foreach (var member in contract.GetMethods().Cast<MethodBase>().Concat(contract.GetConstructors()))
            {
                if (member.GetParameters().Any(p => Forbidden(p.ParameterType))) return true;
                if (member is MethodInfo method &&
                    (Forbidden(method.ReturnType) || method.GetGenericArguments().Any(Forbidden))) return true;
            }
            return false;
        }
    }
}
