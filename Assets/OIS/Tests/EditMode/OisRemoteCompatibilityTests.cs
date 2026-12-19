using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;

namespace Ois.Rooms.Tests
{
    // Resolve the Editor-only predefined assembly without introducing runtime or
    // Editor assembly dependencies into the domain's Edit Mode assembly.
    public sealed class OisRemoteCompatibilityTests
    {
        const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
        const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        static Type Bridge => AppDomain.CurrentDomain.GetAssemblies()
            .Select(assembly => assembly.GetType("Ois.RoomPreview.Editor.OisRemoteCompatibility"))
            .Single(type => type != null);

        [TestCase(false, 0, false)]
        [TestCase(true, 0, true)]
        [TestCase(false, 1, true)]
        [TestCase(true, -1, false)]
        public void SessionGateIsExplicitAndCanDisableACommandLineOptIn(bool commandLine, int sessionOverride, bool expected) =>
            Assert.That(Call("SessionEnabled", commandLine, sessionOverride), Is.EqualTo(expected));

        [TestCase("1.20.1", true, false, false, true, true, true, true)]
        [TestCase("1.20.1.0", true, false, false, true, true, true, true)]
        [TestCase("1.20.0", true, false, false, true, true, true, false)]
        [TestCase("1.20.2", true, false, false, true, true, true, false)]
        [TestCase("1.20.1.1", true, false, false, true, true, true, false)]
        [TestCase("1.20.1", false, false, false, true, true, true, false)]
        [TestCase("1.20.1", true, true, false, true, true, true, false)]
        [TestCase("1.20.1", true, false, true, true, true, true, false)]
        [TestCase("1.20.1", true, false, false, false, true, true, false)]
        [TestCase("1.20.1", true, false, false, true, false, true, false)]
        [TestCase("1.20.1", true, false, false, true, true, false, false)]
        public void GuardRequiresThePinnedBrokenLookupAndRealHandler(string version, bool enabled, bool oldResolved,
            bool packageResolved, bool movedResolved, bool matchingApi, bool handler, bool expected) =>
            Assert.That(Call("CanApply", new Version(version), enabled, oldResolved, packageResolved, movedResolved, matchingApi, handler), Is.EqualTo(expected));

        [Test]
        public void RegistrationReconcilesDuplicatesReplacementDisableAndTeardownByExactDelegate()
        {
            var added = new List<Func<IntPtr, bool>>();
            var removed = new List<Func<IntPtr, bool>>();
            var type = Bridge.GetNestedType("HandlerRegistration", BindingFlags.NonPublic);
            var registration = type.GetConstructor(Instance, null,
                new[] { typeof(Action<Func<IntPtr, bool>>), typeof(Action<Func<IntPtr, bool>>) }, null)
                .Invoke(new object[] { (Action<Func<IntPtr, bool>>)added.Add, (Action<Func<IntPtr, bool>>)removed.Add });
            var reconcile = type.GetMethod("Reconcile", Instance);
            Func<IntPtr, bool> first = _ => false;
            Func<IntPtr, bool> replacement = _ => true;
            try
            {
                reconcile.Invoke(registration, new object[] { first });
                reconcile.Invoke(registration, new object[] { first });
                CollectionAssert.AreEqual(new[] { first }, added);
                Assert.That(removed, Is.Empty);
                reconcile.Invoke(registration, new object[] { replacement });
                CollectionAssert.AreEqual(new[] { first }, removed);
                CollectionAssert.AreEqual(new[] { first, replacement }, added);
                reconcile.Invoke(registration, new object[] { null });
                CollectionAssert.AreEqual(new[] { first, replacement }, removed);
                reconcile.Invoke(registration, new object[] { replacement });
            }
            finally { ((IDisposable)registration).Dispose(); }
            ((IDisposable)registration).Dispose();
            CollectionAssert.AreEqual(new[] { first, replacement, replacement }, removed);
        }

        [Test]
        public void ApiGuardRequiresBothMatchingStaticDelegateMethods()
        {
            Assert.That(HasMethods(typeof(MatchingApi)), Is.True);
            Assert.That(HasMethods(typeof(WrongApi)), Is.False);
            Assert.That(HasMethods(null), Is.False);
        }

        [Test]
        public void InstalledPackageShapeCanBeInspectedWithoutNativeRegistrationOrMessages()
        {
            var input = Type.GetType("UnityEngine.InputSystem.InputSystem, Unity.InputSystem", true);
            var support = input.Assembly.GetType("UnityEngine.InputSystem.UnityRemoteSupport", true);
            var moved = Type.GetType("UnityEditor.Remote.GenericRemote, UnityEditor.GenericRemoteModule", true);
            Assert.That(HasMethods(moved), Is.True, "The actual Editor API must accept exactly the package delegate type.");
            var handler = (Func<IntPtr, bool>)support.GetMethod("GetMessageHandlerForTesting", Static).Invoke(null, null);
            Assert.That(handler.Method.DeclaringType, Is.SameAs(support));
            Assert.That(handler.Method.Name, Is.EqualTo("ProcessMessageFromUnityRemote"));
            var registered = support.GetField("s_RegisteredNativeHandler", Static).GetValue(null) as Func<IntPtr, bool>;
            if (registered != null) Assert.That(registered, Is.EqualTo(handler));
            // Intentionally never invoke the callback or native Add/Remove.
        }

        static object Call(string name, params object[] values) => Bridge.GetMethod(name, Static).Invoke(null, values);
        static bool HasMethods(Type type)
        {
            var arguments = new object[] { type, null, null };
            return (bool)Bridge.GetMethod("TryMethods", Static).Invoke(null, arguments);
        }

        static class MatchingApi
        {
            public static void AddMessageHandler(Func<IntPtr, bool> handler) { }
            public static void RemoveMessageHandler(Func<IntPtr, bool> handler) { }
        }
        static class WrongApi
        {
            public static void AddMessageHandler(Action<IntPtr> handler) { }
            public static void RemoveMessageHandler(Func<IntPtr, bool> handler) { }
        }
    }
}
