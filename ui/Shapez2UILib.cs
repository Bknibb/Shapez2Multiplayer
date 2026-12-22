using Core.Logging;
using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;

namespace Shapez2UILib
{
    public class Shapez2UILib : IDisposable
    {
        public static ILogger logger;
        private readonly Harmony harmony;
        public Shapez2UILib(ILogger logger)
        {
            Shapez2UILib.logger = logger;
            harmony = new Harmony("local.factorycoop.Shapez2UILib");
            harmony.PatchAll(Assembly.GetExecutingAssembly());
            harmony.PatchAll(typeof(MainMenuUIRegistrar));
            harmony.PatchAll(typeof(UIHook));
        }
        public void Dispose()
        {
            harmony.UnpatchSelf();
        }
    }
}
