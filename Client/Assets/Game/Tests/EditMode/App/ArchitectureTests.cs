using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using NUnit.Framework;

namespace Game.App.Tests
{
    [Category("App"), Category("Session")]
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

        [Test, Category("BackendContract")]
        public void PublicAppContractsDoNotExposeRules()
        {
            var leaks = App.GetExportedTypes().Where(ExposesRules).Select(t => t.FullName);
            Assert.That(leaks, Is.Empty);
        }

        [Test, Category("BackendContract")]
        public void BattleContractsArePublicAndOnlyDependOnAppAndFrameworkTypes()
        {
            foreach (var type in new[] { typeof(IBattleStore), typeof(StoredBattle), typeof(ConfirmedBattle),
                typeof(BattleSession), typeof(BattleSnapshot), typeof(BattleRequest), typeof(ActionPreview),
                typeof(Submission), typeof(CommittedChanges), typeof(EffectView), typeof(OpeningView),
                typeof(IGameBackend), typeof(BattleStartRequest), typeof(DeploymentPlan), typeof(DeploymentInspection),
                typeof(BattleResultSubmission), typeof(PendingBattleResult), typeof(BattleReceipt),
                typeof(IBattleResultEncoder), typeof(BattleResultSync), typeof(BattleAccess) })
            {
                Assert.That(type.IsPublic, Is.True);
                Assert.That(ExposesRules(type), Is.False, type.Name);
            }
            Assert.That(typeof(StoredBattle).GetConstructors(), Is.Empty);
            Assert.That(typeof(ConfirmedBattle).GetConstructors(), Is.Empty);
            Assert.That(typeof(Adapters.BattleContent).GetMethods().Where(m => m.ReturnType == typeof(ConfirmedBattle)),
                Is.Empty, "Only the backend may issue a confirmation.");
            Assert.That(typeof(BattleSession).GetConstructors(), Is.Empty);
        }

        [Test]
        public void AppEnumProjectionsPreserveNamesAndValues()
        {
            foreach (var type in App.GetExportedTypes().Where(t => t.IsEnum))
            {
                string name = type.Name switch
                {
                    "BattleAction" => "CommandKind",
                    "Rejection" => "CommandRejection",
                    "OpeningFallback" => "TutorialFallback",
                    _ => type.Name
                };
                var source = Rules.GetType("Game.Rules." + name);
                if (source == null) continue;
                Assert.That(Enum.GetNames(type), Is.EqualTo(Enum.GetNames(source)), name);
                Assert.That(Enum.GetValues(type).Cast<object>().Select(Convert.ToInt32), Is.EqualTo(Enum.GetValues(source).Cast<object>().Select(Convert.ToInt32)), name);
            }
        }

        private sealed class Constructor<T> { public Constructor(IList<T> items) { } }
        private interface IAsync<T> { Task<IReadOnlyDictionary<string, T[]>> Read(); }
        private interface IState<T> { T Current { get; } }
        private delegate void Notify<T>(T value);

        [Test]
        public void GuardCatchesNestedConstructorDelegatePropertyAndAsyncSignatures()
        {
            var cell = Rules.GetType("Game.Rules.Cell", throwOnError: true);
            foreach (var type in new[] { typeof(Constructor<>), typeof(IAsync<>), typeof(IState<>), typeof(Notify<>) })
            {
                Assert.That(ExposesRules(type.MakeGenericType(cell)), Is.True, type.Name);
                Assert.That(ExposesRules(type.MakeGenericType(typeof(CellPosition))), Is.False);
            }
        }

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
