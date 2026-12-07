using System;
using System.Linq;
using System.Reflection;
using LSPD_First_Response.Mod.API;
using Rage;

namespace DELIB_Interactions
{
    /// <summary>
    /// Optional link to DELIB_K9 (DELIB_K9.K9Api) found by reflection, so neither plugin needs
    /// the other installed. Re-resolves every 5 seconds while K9 is missing.
    /// </summary>
    internal static class K9Bridge
    {
        private static Func<Entity, bool> _canSniff;
        private static Func<Ped, bool> _sniffPed;
        private static Func<Vehicle, bool> _sniffVehicle;
        private static int _lastResolveTick;
        private static bool _resolvedOnce;
        private static bool _loggedMissing;
        private const int RetryMs = 5000;

        internal static bool IsAvailable { get { return Resolve(); } }

        private static bool Resolve()
        {
            if (_canSniff != null) return true;
            if (_resolvedOnce && unchecked(Environment.TickCount - _lastResolveTick) < RetryMs) return false;
            _resolvedOnce = true;
            _lastResolveTick = Environment.TickCount;
            try
            {
                Assembly asm = null;
                try
                {
                    asm = Functions.GetAllUserPlugins().LastOrDefault(a => a != null &&
                        string.Equals(a.GetName().Name, "DELIB_K9", StringComparison.OrdinalIgnoreCase));
                }
                catch { }
                if (asm == null)
                {
                    asm = AppDomain.CurrentDomain.GetAssemblies().LastOrDefault(a => a != null &&
                        string.Equals(a.GetName().Name, "DELIB_K9", StringComparison.OrdinalIgnoreCase));
                }
                if (asm == null)
                {
                    if (!_loggedMissing) { _loggedMissing = true; Game.LogTrivial("[DELIB_Interactions] DELIB_K9 not found; K9 Sniff hidden."); }
                    return false;
                }
                Type api = asm.GetType("DELIB_K9.K9Api", false);
                if (api == null) return false;
                MethodInfo can = api.GetMethod("CanSniff", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(Entity) }, null);
                MethodInfo ped = api.GetMethod("SniffPed", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(Ped) }, null);
                MethodInfo veh = api.GetMethod("SniffVehicle", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(Vehicle) }, null);
                if (can == null || ped == null || veh == null)
                {
                    Game.LogTrivial("[DELIB_Interactions] DELIB_K9 found but K9Api is missing methods; K9 Sniff hidden.");
                    return false;
                }
                _sniffPed = (Func<Ped, bool>)Delegate.CreateDelegate(typeof(Func<Ped, bool>), ped);
                _sniffVehicle = (Func<Vehicle, bool>)Delegate.CreateDelegate(typeof(Func<Vehicle, bool>), veh);
                _canSniff = (Func<Entity, bool>)Delegate.CreateDelegate(typeof(Func<Entity, bool>), can);
                Game.LogTrivial("[DELIB_Interactions] linked to DELIB_K9 K9Api.");
                return true;
            }
            catch (Exception ex)
            {
                Game.LogTrivial("[DELIB_Interactions] DELIB_K9 link failed: " + ex.GetType().Name + ": " + ex.Message);
                _canSniff = null;
                return false;
            }
        }

        // ----- v2 (vehicle + stay/follow); optional so an older DELIB_K9 still works for Sniff -----
        private static bool _v2Tried;
        private static Func<Ped> _getPartner;
        private static Func<bool> _isEquipped;
        private static bool _isEquippedTried;
        private static Func<bool> _isInVehicle;
        private static Func<Vehicle> _getVehicle;
        private static Func<bool> _isStaying;
        private static Func<Vehicle, bool> _canLoadInto;
        private static Func<Vehicle, bool> _loadInto;
        private static Func<bool> _exitVehicle;
        private static Func<bool> _toggleStayFollow;
        private static Func<Vehicle> _nearestLoad;

        private static bool ResolveV2()
        {
            if (_getPartner != null) return true;
            if (!Resolve()) return false;
            if (_v2Tried) return false;
            _v2Tried = true;
            try
            {
                Type api = _canSniff.Method.DeclaringType;
                const BindingFlags F = BindingFlags.Public | BindingFlags.Static;
                MethodInfo gp = api.GetMethod("GetPartner", F, null, Type.EmptyTypes, null);
                MethodInfo iv = api.GetMethod("IsPartnerInVehicle", F, null, Type.EmptyTypes, null);
                MethodInfo gv = api.GetMethod("GetPartnerVehicle", F, null, Type.EmptyTypes, null);
                MethodInfo st = api.GetMethod("IsPartnerStaying", F, null, Type.EmptyTypes, null);
                MethodInfo cl = api.GetMethod("CanLoadInto", F, null, new[] { typeof(Vehicle) }, null);
                MethodInfo li = api.GetMethod("LoadIntoVehicle", F, null, new[] { typeof(Vehicle) }, null);
                MethodInfo ex = api.GetMethod("ExitVehicle", F, null, Type.EmptyTypes, null);
                MethodInfo tg = api.GetMethod("ToggleStayFollow", F, null, Type.EmptyTypes, null);
                MethodInfo nv = api.GetMethod("FindNearestLoadVehicle", F, null, Type.EmptyTypes, null);
                if (gp == null || iv == null || gv == null || st == null || cl == null || li == null || ex == null || tg == null)
                {
                    Game.LogTrivial("[DELIB_Interactions] DELIB_K9 has no vehicle/stay API (update DELIB_K9); K9 vehicle options hidden.");
                    return false;
                }
                _isInVehicle = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), iv);
                _getVehicle = (Func<Vehicle>)Delegate.CreateDelegate(typeof(Func<Vehicle>), gv);
                _isStaying = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), st);
                _canLoadInto = (Func<Vehicle, bool>)Delegate.CreateDelegate(typeof(Func<Vehicle, bool>), cl);
                _loadInto = (Func<Vehicle, bool>)Delegate.CreateDelegate(typeof(Func<Vehicle, bool>), li);
                _exitVehicle = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), ex);
                _toggleStayFollow = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), tg);
                _getPartner = (Func<Ped>)Delegate.CreateDelegate(typeof(Func<Ped>), gp);
                if (nv != null) _nearestLoad = (Func<Vehicle>)Delegate.CreateDelegate(typeof(Func<Vehicle>), nv);
                return true;
            }
            catch (Exception e)
            {
                Game.LogTrivial("[DELIB_Interactions] DELIB_K9 v2 link failed: " + e.Message);
                _getPartner = null;
                return false;
            }
        }

        internal static Ped GetPartner()
        {
            if (!ResolveV2()) return null;
            try { Ped p = _getPartner(); return p != null && p.Exists() ? p : null; } catch { return null; }
        }

        /// <summary>
        /// True when a K9 is equipped. Uses K9Api.IsEquipped (cached, AV-safe) when present.
        /// If DELIB_K9 is missing or the call fails, returns false and does not throw.
        /// </summary>
        internal static bool IsPartnerEquipped()
        {
            try
            {
                if (!Resolve()) return false;
                if (_isEquipped == null && !_isEquippedTried)
                {
                    _isEquippedTried = true;
                    Type api = _canSniff != null ? _canSniff.Method.DeclaringType : null;
                    if (api != null)
                    {
                        var F = BindingFlags.Public | BindingFlags.Static;
                        MethodInfo eq = api.GetMethod("IsEquipped", F, null, Type.EmptyTypes, null);
                        if (eq == null) eq = api.GetMethod("IsPartnerDeployed", F, null, Type.EmptyTypes, null);
                        if (eq != null) _isEquipped = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), eq);
                    }
                }
                if (_isEquipped != null) return _isEquipped();
                return GetPartner() != null;
            }
            catch
            {
                return false;
            }
        }

        internal static bool IsPartner(Ped ped)
        {
            if (ped == null || !ped.Exists()) return false;
            Ped dog = GetPartner();
            return dog != null && dog == ped;
        }

        internal static bool IsInVehicle() { if (!ResolveV2()) return false; try { return _isInVehicle(); } catch { return false; } }
        internal static Vehicle PartnerVehicle() { if (!ResolveV2()) return null; try { return _getVehicle(); } catch { return null; } }
        internal static bool IsStaying() { if (!ResolveV2()) return false; try { return _isStaying(); } catch { return false; } }
        internal static Vehicle NearestLoadVehicle()
        {
            if (!ResolveV2() || _nearestLoad == null) return null;
            try { Vehicle v = _nearestLoad(); return v != null && v.Exists() ? v : null; } catch { return null; }
        }

        internal static bool CanLoadInto(Vehicle v) { if (!ResolveV2() || v == null || !v.Exists()) return false; try { return _canLoadInto(v); } catch { return false; } }

        /// <summary>null when DELIB_K9 (v2) isn't available.</summary>
        internal static bool? LoadInto(Vehicle v) { if (!ResolveV2()) return null; try { return _loadInto(v); } catch (Exception e) { Game.LogTrivial("[DELIB_Interactions] K9 load failed: " + e); return false; } }
        internal static bool? ExitVehicle() { if (!ResolveV2()) return null; try { return _exitVehicle(); } catch (Exception e) { Game.LogTrivial("[DELIB_Interactions] K9 exit failed: " + e); return false; } }
        internal static bool? ToggleStayFollow() { if (!ResolveV2()) return null; try { return _toggleStayFollow(); } catch (Exception e) { Game.LogTrivial("[DELIB_Interactions] K9 stay/follow failed: " + e); return null; } }

        internal static bool CanSniff(Entity target)
        {
            if (target == null || !target.Exists() || !Resolve()) return false;
            try { return _canSniff(target); }
            catch { return false; }
        }

        /// <summary>Returns null if DELIB_K9 is not available, otherwise whether the sniff started.</summary>
        internal static bool? SniffPed(Ped ped)
        {
            if (!Resolve()) return null;
            try { return _sniffPed(ped); }
            catch (Exception ex) { Game.LogTrivial("[DELIB_Interactions] K9 SniffPed failed: " + ex); return false; }
        }

        internal static bool? SniffVehicle(Vehicle vehicle)
        {
            if (!Resolve()) return null;
            try { return _sniffVehicle(vehicle); }
            catch (Exception ex) { Game.LogTrivial("[DELIB_Interactions] K9 SniffVehicle failed: " + ex); return false; }
        }
        // ----- v3 (self menu): capabilities, sniff-nearest / pick, and the Track / Send / Recall stubs -----
        private static bool _v3Tried;
        private static Func<int> _capabilities;
        private static Func<Ped, bool> _track;
        private static Func<Ped, bool> _send;
        private static Func<bool> _recall;
        private static Func<float, bool> _sniffNearest;
        private static Func<bool, bool> _pickSniff;
        private static Func<bool> _beginLookSniff;
        private static Func<bool> _isTargeting;
        private static Func<bool> _isDrugPartner;
        private static bool _isTargetingTried;

        internal const int CapTrack = 1;
        internal const int CapSend = 2;
        internal const int CapRecall = 4;

        private static bool ResolveV3()
        {
            if (_capabilities != null) return true;
            if (!Resolve()) return false;
            if (_v3Tried) return false;
            _v3Tried = true;
            try
            {
                Type api = _canSniff.Method.DeclaringType;
                const BindingFlags F = BindingFlags.Public | BindingFlags.Static;
                MethodInfo cap = api.GetMethod("GetCapabilities", F, null, Type.EmptyTypes, null);
                MethodInfo tr = api.GetMethod("TrackSuspect", F, null, new[] { typeof(Ped) }, null);
                MethodInfo se = api.GetMethod("SendToApprehend", F, null, new[] { typeof(Ped) }, null);
                MethodInfo rc = api.GetMethod("Recall", F, null, Type.EmptyTypes, null);
                MethodInfo sn = api.GetMethod("SniffNearest", F, null, new[] { typeof(float) }, null);
                MethodInfo pk = api.GetMethod("PickSniffTarget", F, null, new[] { typeof(bool) }, null);
                MethodInfo look = api.GetMethod("BeginLookSniff", F, null, Type.EmptyTypes, null);
                MethodInfo tg = api.GetMethod("IsTargeting", F, null, Type.EmptyTypes, null);
                MethodInfo drug = api.GetMethod("IsDrugPartner", F, null, Type.EmptyTypes, null);
                if (look != null) _beginLookSniff = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), look);
                if (tg != null) _isTargeting = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), tg);
                if (drug != null) _isDrugPartner = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), drug);
                if (cap == null || tr == null || se == null || rc == null || sn == null || pk == null)
                {
                    Game.LogTrivial("[DELIB_Interactions] DELIB_K9 has no v3 API (update DELIB_K9); self-menu K9 extras limited.");
                    return false;
                }
                _track = (Func<Ped, bool>)Delegate.CreateDelegate(typeof(Func<Ped, bool>), tr);
                _send = (Func<Ped, bool>)Delegate.CreateDelegate(typeof(Func<Ped, bool>), se);
                _recall = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), rc);
                _sniffNearest = (Func<float, bool>)Delegate.CreateDelegate(typeof(Func<float, bool>), sn);
                _pickSniff = (Func<bool, bool>)Delegate.CreateDelegate(typeof(Func<bool, bool>), pk);
                _capabilities = (Func<int>)Delegate.CreateDelegate(typeof(Func<int>), cap);
                return true;
            }
            catch (Exception e)
            {
                Game.LogTrivial("[DELIB_Interactions] DELIB_K9 v3 link failed: " + e.Message);
                _capabilities = null;
                return false;
            }
        }

        /// <summary>True when the linked DELIB_K9 has the v3 self-menu API.</summary>
        internal static bool HasV3 { get { return ResolveV3(); } }

        /// <summary>Bit mask of the Track / Send / Recall features that are really built (0 on a stub or old K9).</summary>
        internal static int Capabilities()
        {
            if (!ResolveV3()) return 0;
            try { return _capabilities(); } catch { return 0; }
        }

        internal static bool? SniffNearest(float range) { if (!ResolveV3()) return null; try { return _sniffNearest(range); } catch (Exception e) { Game.LogTrivial("[DELIB_Interactions] K9 SniffNearest failed: " + e); return false; } }
        internal static bool? PickSniff(bool vehicle) { if (!ResolveV3()) return null; try { return _pickSniff(vehicle); } catch (Exception e) { Game.LogTrivial("[DELIB_Interactions] K9 PickSniff failed: " + e); return false; } }

        internal static bool HasLookSniff { get { ResolveV3(); return _beginLookSniff != null; } }

        /// <summary>True when the linked K9 is the Labrador drug dog. False if K9 is missing, a bite dog, or the API is old.</summary>
        internal static bool IsDrugPartner()
        {
            try
            {
                if (!Resolve()) return false;
                if (_isDrugPartner == null)
                {
                    Type api = _canSniff.Method.DeclaringType;
                    MethodInfo drug = api.GetMethod("IsDrugPartner", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
                    if (drug == null) return false;
                    _isDrugPartner = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), drug);
                }
                return _isDrugPartner();
            }
            catch { return false; }
        }

        internal static bool? BeginLookSniff()
        {
            if (!ResolveV3()) return null;
            if (_beginLookSniff == null) return false;
            try { return _beginLookSniff(); }
            catch (Exception e) { Game.LogTrivial("[DELIB_Interactions] K9 BeginLookSniff failed: " + e); return false; }
        }

        internal static bool IsTargeting()
        {
            try
            {
                if (_isTargeting != null) return _isTargeting();
                if (_isTargetingTried || !Resolve()) return false;
                _isTargetingTried = true;
                Type api = _canSniff.Method.DeclaringType;
                MethodInfo tg = api.GetMethod("IsTargeting", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static, null, Type.EmptyTypes, null);
                if (tg == null) return false;
                _isTargeting = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), tg);
                return _isTargeting();
            }
            catch { return false; }
        }
        internal static bool? Track(Ped target) { if (!ResolveV3()) return null; try { return _track(target); } catch (Exception e) { Game.LogTrivial("[DELIB_Interactions] K9 Track failed: " + e); return false; } }
        internal static bool? Send(Ped target) { if (!ResolveV3()) return null; try { return _send(target); } catch (Exception e) { Game.LogTrivial("[DELIB_Interactions] K9 Send failed: " + e); return false; } }
        internal static bool? Recall() { if (!ResolveV3()) return null; try { return _recall(); } catch (Exception e) { Game.LogTrivial("[DELIB_Interactions] K9 Recall failed: " + e); return false; } }
    }
}