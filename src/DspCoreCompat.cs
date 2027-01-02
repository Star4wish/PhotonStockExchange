using System;
using System.IO;
using System.Reflection;
using System.Runtime.ExceptionServices;
using DSPCore;

namespace StockExchange
{
    /// <summary>
    /// DSPCore 双版本兼容层。
    /// 同时支持 R2 DSPModding-DSPCore-0.3.0（AssemblyVersion 0.0.0.0）与较新的本地
    /// DSPCore 0.3.0+27ea419（AssemblyVersion 0.3.0.0）。
    /// 所有版本差异均集中在此处通过反射处理，其余代码只面向本层的统一签名。
    /// </summary>
    internal static class DspCoreCompat
    {
        private const BindingFlags PublicStatic = BindingFlags.Public | BindingFlags.Static;
        private const BindingFlags PublicInstance = BindingFlags.Public | BindingFlags.Instance;

        // ---- 反射缓存：静态构造时解析一次，类型初始化保证线程安全与幂等 ----
        private static readonly MethodInfo RegisterTabNewer;     // RegisterTab(ModContext, string, string, string)
        private static readonly MethodInfo RegisterTabR2;        // RegisterTab(ModContext, string, string, string, int)
        private static readonly MethodInfo CreateRecipeNewer;    // CreateRecipe(ProtoStableId, RecipeType, double, ItemAmount[], ItemAmount[])
        private static readonly MethodInfo CreateRecipeR2;       // CreateRecipe(ProtoStableId, ItemAmount[], ItemAmount[], ERecipeType)
        private static readonly MethodInfo ToRecipeType;         // DSPCore.RecipeType.op_Implicit(ERecipeType)
        private static readonly PropertyInfo SaveProperty;       // ModContext.Save（新版本）
        private static readonly PropertyInfo GlobalDataProperty; // ModContext.GlobalData（新版本）
        private static readonly MethodInfo SaveContextRegister;  // SaveContext.Register(load, save, options)
        private static readonly MethodInfo GlobalDataLoad;       // GlobalDataContext.Load(load)
        private static readonly MethodInfo GlobalDataSave;       // GlobalDataContext.Save(save)
        private static readonly MethodInfo R2Save;               // ModExtensions.Save(mod, save, load, options)
        private static readonly MethodInfo R2GlobalSave;         // ModExtensions.GlobalSave(mod, save, load, init)
        private static readonly MethodInfo R2SaveGlobal;         // ModExtensions.SaveGlobal(mod)
        private static readonly MethodInfo GridIndexInstance;    // TabSlot.GridIndex(int, int)（新版本公开实例方法）
        private static readonly MethodInfo GridIndexStatic;      // TabSlot.GridIndex(TabSlot, int, int)（R2 公开静态方法）

        static DspCoreCompat()
        {
            MethodInfo[] modExtensionsMethods = typeof(ModExtensions).GetMethods(PublicStatic);
            foreach (MethodInfo method in modExtensionsMethods)
            {
                ParameterInfo[] ps = method.GetParameters();
                switch (method.Name)
                {
                    case "RegisterTab":
                        if (ps.Length == 4 &&
                            ps[0].ParameterType == typeof(ModContext) &&
                            ps[1].ParameterType == typeof(string) &&
                            ps[2].ParameterType == typeof(string) &&
                            ps[3].ParameterType == typeof(string))
                        {
                            RegisterTabNewer = method;
                        }
                        else if (ps.Length == 5 &&
                                 ps[0].ParameterType == typeof(ModContext) &&
                                 ps[1].ParameterType == typeof(string) &&
                                 ps[2].ParameterType == typeof(string) &&
                                 ps[3].ParameterType == typeof(string) &&
                                 ps[4].ParameterType == typeof(int))
                        {
                            RegisterTabR2 = method;
                        }
                        break;

                    case "Save":
                        if (ps.Length == 4 &&
                            ps[0].ParameterType == typeof(ModContext) &&
                            ps[1].ParameterType == typeof(Action<BinaryWriter>) &&
                            ps[2].ParameterType == typeof(Action<BinaryReader>) &&
                            ps[3].ParameterType == typeof(Action<SaveOptions>))
                        {
                            R2Save = method;
                        }
                        break;

                    case "GlobalSave":
                        if (ps.Length == 4 &&
                            ps[0].ParameterType == typeof(ModContext) &&
                            ps[1].ParameterType == typeof(Action<BinaryWriter>) &&
                            ps[2].ParameterType == typeof(Action<BinaryReader>) &&
                            ps[3].ParameterType == typeof(Action))
                        {
                            R2GlobalSave = method;
                        }
                        break;

                    case "SaveGlobal":
                        if (ps.Length == 1 && ps[0].ParameterType == typeof(ModContext))
                        {
                            R2SaveGlobal = method;
                        }
                        break;
                }
            }

            Type recipeTypeType = null;
            MethodInfo[] protoContextMethods = typeof(ProtoPhaseContext).GetMethods(PublicInstance);
            foreach (MethodInfo method in protoContextMethods)
            {
                if (method.Name != "CreateRecipe")
                {
                    continue;
                }
                ParameterInfo[] ps = method.GetParameters();
                if (ps.Length == 5 &&
                    ps[0].ParameterType == typeof(ProtoStableId) &&
                    ps[1].ParameterType.Name == "RecipeType" &&
                    ps[2].ParameterType == typeof(double) &&
                    ps[3].ParameterType == typeof(ItemAmount[]) &&
                    ps[4].ParameterType == typeof(ItemAmount[]))
                {
                    CreateRecipeNewer = method;
                    recipeTypeType = ps[1].ParameterType;
                }
                else if (ps.Length == 4 &&
                         ps[0].ParameterType == typeof(ProtoStableId) &&
                         ps[1].ParameterType == typeof(ItemAmount[]) &&
                         ps[2].ParameterType == typeof(ItemAmount[]) &&
                         ps[3].ParameterType == typeof(ERecipeType))
                {
                    CreateRecipeR2 = method;
                }
            }

            if (recipeTypeType != null)
            {
                ToRecipeType = recipeTypeType.GetMethod(
                    "op_Implicit",
                    PublicStatic,
                    null,
                    new[] { typeof(ERecipeType) },
                    null);
            }
            GridIndexInstance = typeof(TabSlot).GetMethod(
                "GridIndex",
                PublicInstance,
                null,
                new[] { typeof(int), typeof(int) },
                null);
            GridIndexStatic = typeof(TabSlot).GetMethod(
                "GridIndex",
                PublicStatic,
                null,
                new[] { typeof(TabSlot), typeof(int), typeof(int) },
                null);

            SaveProperty = typeof(ModContext).GetProperty("Save", PublicInstance);
            GlobalDataProperty = typeof(ModContext).GetProperty("GlobalData", PublicInstance);

            if (SaveProperty != null)
            {
                SaveContextRegister = SaveProperty.PropertyType.GetMethod(
                    "Register",
                    PublicInstance,
                    null,
                    new[] { typeof(Action<BinaryReader>), typeof(Action<BinaryWriter>), typeof(Action<SaveOptions>) },
                    null);
            }

            if (GlobalDataProperty != null)
            {
                GlobalDataLoad = GlobalDataProperty.PropertyType.GetMethod(
                    "Load",
                    PublicInstance,
                    null,
                    new[] { typeof(Action<BinaryReader>) },
                    null);
                GlobalDataSave = GlobalDataProperty.PropertyType.GetMethod(
                    "Save",
                    PublicInstance,
                    null,
                    new[] { typeof(Action<BinaryWriter>) },
                    null);
            }
        }

        /// <summary>
        /// 注册自定义分页。新版本优先使用 4 参数重载；R2 回退到 5 参数重载并传 order = 0。
        /// </summary>
        internal static TabSlot RegisterTab(ModContext mod, string id, string titleKey, string iconPath)
        {
            if (mod == null)
            {
                throw new ArgumentNullException(nameof(mod));
            }

            if (RegisterTabNewer != null)
            {
                return (TabSlot)InvokeUnwrapped(
                    RegisterTabNewer,
                    null,
                    new object[] { mod, id, titleKey, iconPath });
            }

            if (RegisterTabR2 != null)
            {
                return (TabSlot)InvokeUnwrapped(
                    RegisterTabR2,
                    null,
                    new object[] { mod, id, titleKey, iconPath, 0 });
            }

            throw new InvalidOperationException(
                "DSPCore compatibility: neither RegisterTab(ModContext,string,string,string) nor " +
                "RegisterTab(ModContext,string,string,string,int) was not found on ModExtensions.");
        }

        /// <summary>
        /// 计算分页内的图标网格索引。
        /// 新版本为公开实例方法 tab.GridIndex(row, index)；R2 为公开静态方法 TabSlot.GridIndex(tab, row, index)。
        /// </summary>
        internal static int GridIndex(TabSlot tab, int row, int index)
        {
            if (GridIndexInstance != null)
            {
                return (int)InvokeUnwrapped(GridIndexInstance, tab, new object[] { row, index });
            }

            if (GridIndexStatic != null)
            {
                return (int)InvokeUnwrapped(GridIndexStatic, null, new object[] { tab, row, index });
            }

            throw new InvalidOperationException(
                "DSPCore compatibility: neither TabSlot.GridIndex(int,int) instance method nor " +
                "TabSlot.GridIndex(TabSlot,int,int) static method was found.");
        }

        /// <summary>
        /// 创建配方。新版本为 (id, RecipeType, seconds, inputs, outputs)；R2 为 (id, inputs, outputs, ERecipeType)。
        /// </summary>
        internal static RecipeProtoBuilder CreateRecipe(
            ProtoPhaseContext data,
            ProtoStableId id,
            ERecipeType recipeType,
            double seconds,
            ItemAmount[] inputs,
            ItemAmount[] outputs)
        {
            if (data == null)
            {
                throw new ArgumentNullException(nameof(data));
            }

            if (CreateRecipeNewer != null)
            {
                if (ToRecipeType == null)
                {
                    throw new InvalidOperationException(
                        "DSPCore compatibility: DSPCore.RecipeType.op_Implicit(ERecipeType) was not found.");
                }

                // MethodInfo.Invoke 不会应用 C# 隐式转换，必须先显式把 ERecipeType 转成 DSPCore.RecipeType。
                object convertedRecipeType = InvokeUnwrapped(ToRecipeType, null, new object[] { recipeType });
                return (RecipeProtoBuilder)InvokeUnwrapped(
                    CreateRecipeNewer,
                    data,
                    new object[] { id, convertedRecipeType, seconds, inputs, outputs });
            }

            if (CreateRecipeR2 != null)
            {
                // R2 参数顺序为 (id, inputs, outputs, recipeType)。
                RecipeProtoBuilder builder = (RecipeProtoBuilder)InvokeUnwrapped(
                    CreateRecipeR2,
                    data,
                    new object[] { id, inputs, outputs, recipeType });

                // R2 的 CreateRecipe 不接收时长，这里按 tick 补上，避免调用方忘记设置。
                builder.TimeSpend(Math.Max(1, (int)Math.Round(seconds * 60.0)));
                return builder;
            }

            throw new InvalidOperationException(
                "DSPCore compatibility: neither " +
                "CreateRecipe(ProtoStableId,RecipeType,double,ItemAmount[],ItemAmount[]) nor " +
                "CreateRecipe(ProtoStableId,ItemAmount[],ItemAmount[],ERecipeType) was not found on ProtoPhaseContext.");
        }

        /// <summary>
        /// 注册随存档保存/读取的回调。
        /// 新版本顺序 (load, save, options)；R2 顺序 (mod, save, load, options)，写入器在前。
        /// </summary>
        internal static void RegisterSave(ModContext mod, Action<BinaryReader> load, Action<BinaryWriter> save)
        {
            if (mod == null)
            {
                throw new ArgumentNullException(nameof(mod));
            }
            if (load == null)
            {
                throw new ArgumentNullException(nameof(load));
            }
            if (save == null)
            {
                throw new ArgumentNullException(nameof(save));
            }

            if (SaveProperty != null)
            {
                if (SaveContextRegister == null)
                {
                    throw new InvalidOperationException(
                        "DSPCore compatibility: SaveContext.Register(Action<BinaryReader>,Action<BinaryWriter>,Action<SaveOptions>) was not found.");
                }

                object saveContext = SaveProperty.GetValue(mod, null);
                if (saveContext == null)
                {
                    throw new InvalidOperationException("DSPCore compatibility: ModContext.Save returned null.");
                }

                InvokeUnwrapped(SaveContextRegister, saveContext, new object[] { load, save, null });
                return;
            }

            if (R2Save != null)
            {
                // R2 参数顺序为 (mod, save, load, options)：写入器在前、读取器在后。
                InvokeUnwrapped(R2Save, null, new object[] { mod, save, load, null });
                return;
            }

            throw new InvalidOperationException(
                "DSPCore compatibility: neither ModContext.Save nor " +
                "ModExtensions.Save(ModContext,Action<BinaryWriter>,Action<BinaryReader>,Action<SaveOptions>) was not found.");
        }

        /// <summary>
        /// 注册跨存档全局数据的读取回调。
        /// 新版本直接调用 GlobalDataContext.Load(load)；R2 使用 GlobalSave(mod, save, load, init)（写入器在前）。
        /// </summary>
        internal static void RegisterGlobalData(ModContext mod, Action<BinaryReader> load, Action<BinaryWriter> save)
        {
            if (mod == null)
            {
                throw new ArgumentNullException(nameof(mod));
            }
            if (load == null)
            {
                throw new ArgumentNullException(nameof(load));
            }
            if (save == null)
            {
                throw new ArgumentNullException(nameof(save));
            }

            if (GlobalDataProperty != null)
            {
                if (GlobalDataLoad == null)
                {
                    throw new InvalidOperationException(
                        "DSPCore compatibility: GlobalDataContext.Load(Action<BinaryReader>) was not found.");
                }

                object globalData = GlobalDataProperty.GetValue(mod, null);
                if (globalData == null)
                {
                    throw new InvalidOperationException("DSPCore compatibility: ModContext.GlobalData returned null.");
                }

                InvokeUnwrapped(GlobalDataLoad, globalData, new object[] { load });
                return;
            }

            if (R2GlobalSave != null)
            {
                // R2 参数顺序为 (mod, save, load, init)：写入器在前、读取器在后。
                InvokeUnwrapped(R2GlobalSave, null, new object[] { mod, save, load, null });
                return;
            }

            throw new InvalidOperationException(
                "DSPCore compatibility: neither ModContext.GlobalData nor " +
                "ModExtensions.GlobalSave(ModContext,Action<BinaryWriter>,Action<BinaryReader>,Action) was not found.");
        }

        /// <summary>
        /// 立即保存跨存档全局数据。新版本调用 GlobalDataContext.Save(save)；R2 调用 ModExtensions.SaveGlobal(mod)。
        /// </summary>
        internal static void SaveGlobalData(ModContext mod, Action<BinaryWriter> save)
        {
            if (mod == null)
            {
                throw new ArgumentNullException(nameof(mod));
            }
            if (save == null)
            {
                throw new ArgumentNullException(nameof(save));
            }

            if (GlobalDataProperty != null)
            {
                if (GlobalDataSave == null)
                {
                    throw new InvalidOperationException(
                        "DSPCore compatibility: GlobalDataContext.Save(Action<BinaryWriter>) was not found.");
                }

                object globalData = GlobalDataProperty.GetValue(mod, null);
                if (globalData == null)
                {
                    throw new InvalidOperationException("DSPCore compatibility: ModContext.GlobalData returned null.");
                }

                InvokeUnwrapped(GlobalDataSave, globalData, new object[] { save });
                return;
            }

            if (R2SaveGlobal != null)
            {
                InvokeUnwrapped(R2SaveGlobal, null, new object[] { mod });
                return;
            }

            throw new InvalidOperationException(
                "DSPCore compatibility: neither ModContext.GlobalData nor " +
                "ModExtensions.SaveGlobal(ModContext) was not found.");
        }

        /// <summary>
        /// 反射调用，并把 TargetInvocationException 解包为原始异常（保留其堆栈）。
        /// </summary>
        private static object InvokeUnwrapped(MethodInfo method, object target, object[] arguments)
        {
            try
            {
                return method.Invoke(target, arguments);
            }
            catch (TargetInvocationException e) when (e.InnerException != null)
            {
                ExceptionDispatchInfo.Capture(e.InnerException).Throw();
                throw; // 不可达，仅为满足编译器。
            }
        }
    }
}
