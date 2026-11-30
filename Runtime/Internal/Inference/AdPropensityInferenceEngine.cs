using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Asparagus.Sdk.Contracts;

namespace Asparagus.Sdk.Internal.Inference
{
    /// <summary>
    /// Pluggable on-device ad propensity model runner. Decouples model execution from Unity Sentis
    /// so EditMode tests and custom runtimes can supply deterministic runners while production builds
    /// bind dynamically to <c>Unity.InferenceEngine</c> or <c>Unity.Sentis</c> with zero forced dependencies.
    /// </summary>
    public interface IAdPropensityModelRunner : IDisposable
    {
        bool IsModelLoaded { get; }
        string LoadedModelUrl { get; }
        bool TryLoadModel(string sourceUrl, byte[] modelBytes, out bool isBackendUnavailable, out string error);
        bool TryEvaluate(in AdPropensityFeatures features, out double score, out string error);
        void Unload();
    }

    /// <summary>
    /// Zero-dependency dynamic runner binding once via reflection to <c>Unity.InferenceEngine</c>
    /// (<c>com.unity.ai.inference</c>, Unity 6 / Sentis 2.x) or <c>Unity.Sentis</c> (<c>com.unity.sentis</c>)
    /// when installed in the host Unity project. Never throws into host game code and always disposes
    /// native Worker and Tensor handles cleanly.
    /// </summary>
    public sealed class SentisAdPropensityModelRunner : IAdPropensityModelRunner
    {
        private sealed class ResolvedSentisApi
        {
            public bool IsAvailable;
            public bool IsSentis2Api; // true for Unity.InferenceEngine / Sentis 2.x Worker; false for Sentis 1.x WorkerFactory
            public MethodInfo ModelLoaderLoadStream;
            public PropertyInfo ModelInputsProp;
            public FieldInfo ModelInputsField;
            public object CpuBackendValue;
            public ConstructorInfo WorkerCtor;
            public MethodInfo WorkerFactoryCreate;
            public MethodInfo WorkerSetInput;
            public MethodInfo WorkerScheduleZero;
            public MethodInfo WorkerScheduleOne;
            public MethodInfo WorkerScheduleArray;
            public MethodInfo WorkerExecuteZero;
            public MethodInfo WorkerExecuteOne;
            public MethodInfo WorkerExecuteDict;
            public MethodInfo WorkerPeekOutput;
            public Type TensorBaseType;
            public Type TensorFloatType;
            public ConstructorInfo TensorShapeCtor1;
            public ConstructorInfo TensorShapeCtor2;
            public ConstructorInfo TensorShapeCtorParams;
            public ConstructorInfo TensorFloatCtorShapeData;
            public MethodInfo TensorReadbackAndClone;
            public MethodInfo TensorDownloadToArray;
            public MethodInfo TensorMakeReadable;
            public MethodInfo TensorCompleteAndDownload;
            public MethodInfo TensorToReadOnlyArray;
        }

        private struct CachedInputInfo
        {
            public string Name;
            public int Rank;
            public int Dim0;
            public int Dim1;
            public bool IsVector5;
        }

        private static readonly object ApiInitLock = new object();
        private static bool s_apiResolved;
        private static ResolvedSentisApi s_api;

        private readonly object _sync = new object();
        private IDisposable _worker;
        private string _loadedUrl = string.Empty;
        private CachedInputInfo[] _inputs = Array.Empty<CachedInputInfo>();
        private readonly float[] _singleScalarBuf = new float[1];
        private readonly float[] _vector5Buf = new float[5];
        private bool _disposed;

        public bool IsModelLoaded
        {
            get
            {
                lock (_sync)
                {
                    return !_disposed && _worker != null && !string.IsNullOrEmpty(_loadedUrl);
                }
            }
        }

        public string LoadedModelUrl
        {
            get
            {
                lock (_sync)
                {
                    return _loadedUrl;
                }
            }
        }

        public bool TryLoadModel(string sourceUrl, byte[] modelBytes, out bool isBackendUnavailable, out string error)
        {
            isBackendUnavailable = false;
            error = null;

            if (string.IsNullOrEmpty(sourceUrl) || modelBytes == null || modelBytes.Length == 0)
            {
                error = "Empty model URL or bytes.";
                return false;
            }

            ResolvedSentisApi api = GetOrResolveApi();
            if (api == null || !api.IsAvailable)
            {
                isBackendUnavailable = true;
                error = "Neither Unity.InferenceEngine nor Unity.Sentis is installed in this project.";
                return false;
            }

            IDisposable newWorker = null;
            try
            {
                object loadedModel;
                using (MemoryStream ms = new MemoryStream(modelBytes, writable: false))
                {
                    loadedModel = api.ModelLoaderLoadStream.Invoke(null, new object[] { ms });
                }

                if (loadedModel == null)
                {
                    error = "ModelLoader.Load(Stream) returned null.";
                    return false;
                }

                CachedInputInfo[] parsedInputs = ExtractInputs(api, loadedModel);

                object workerObj;
                if (api.IsSentis2Api)
                {
                    workerObj = api.WorkerCtor.Invoke(new object[] { loadedModel, api.CpuBackendValue });
                }
                else
                {
                    workerObj = api.WorkerFactoryCreate.Invoke(null, new object[] { api.CpuBackendValue, loadedModel });
                }

                newWorker = workerObj as IDisposable;
                if (newWorker == null)
                {
                    error = "Sentis worker creation returned null or non-disposable object.";
                    return false;
                }

                lock (_sync)
                {
                    if (_disposed)
                    {
                        SafeDispose(newWorker);
                        error = "Model runner is disposed.";
                        return false;
                    }

                    IDisposable oldWorker = _worker;
                    _worker = newWorker;
                    _loadedUrl = sourceUrl;
                    _inputs = parsedInputs;
                    newWorker = null;
                    SafeDispose(oldWorker);
                }

                return true;
            }
            catch (Exception ex)
            {
                SafeDispose(newWorker);
                error = ex.InnerException != null ? ex.InnerException.Message : ex.Message;
                return false;
            }
        }

        public bool TryEvaluate(in AdPropensityFeatures features, out double score, out string error)
        {
            score = 0d;
            error = null;

            ResolvedSentisApi api = GetOrResolveApi();
            if (api == null || !api.IsAvailable)
            {
                error = "Sentis backend unavailable.";
                return false;
            }

            List<IDisposable> tempTensors = null;
            IDisposable clonedOutput = null;

            try
            {
                lock (_sync)
                {
                    if (_disposed || _worker == null)
                    {
                        error = "No model loaded.";
                        return false;
                    }

                    int inputCount = _inputs != null ? _inputs.Length : 0;
                    if (inputCount == 0)
                    {
                        InvokeZeroInputSchedule(api, _worker);
                    }
                    else if (inputCount == 1 && IsSingleVector5Input(_inputs[0], in features))
                    {
                        FillVector5Buffer(in features, _vector5Buf);
                        object shape = CreateVector5Shape(api, _inputs[0]);
                        object tensor = api.TensorFloatCtorShapeData.Invoke(new object[] { shape, (float[])_vector5Buf.Clone() });
                        TrackDisposable(ref tempTensors, tensor);
                        InvokeSingleInputSchedule(api, _worker, _inputs[0].Name, tensor);
                    }
                    else
                    {
                        Dictionary<string, object> namedTensors = api.IsSentis2Api
                            ? null
                            : new Dictionary<string, object>(inputCount, StringComparer.Ordinal);

                        for (int i = 0; i < inputCount; i++)
                        {
                            string inName = _inputs[i].Name;
                            float val;
                            if (features.TryGetFeatureByName(inName, out bool hasVal, out double dVal))
                            {
                                val = hasVal ? (float)dVal : float.NaN;
                            }
                            else
                            {
                                val = float.NaN;
                            }

                            _singleScalarBuf[0] = val;
                            object shape = CreateScalarShape(api, _inputs[i]);
                            object tensor = api.TensorFloatCtorShapeData.Invoke(new object[] { shape, new float[] { val } });
                            TrackDisposable(ref tempTensors, tensor);

                            if (api.IsSentis2Api && api.WorkerSetInput != null)
                            {
                                api.WorkerSetInput.Invoke(_worker, new object[] { inName, tensor });
                            }
                            else if (namedTensors != null)
                            {
                                namedTensors[inName] = tensor;
                            }
                        }

                        if (api.IsSentis2Api)
                        {
                            InvokeZeroInputSchedule(api, _worker);
                        }
                        else
                        {
                            InvokeDictExecute(api, _worker, namedTensors);
                        }
                    }

                    object outputObj = api.WorkerPeekOutput.Invoke(_worker, Array.Empty<object>());
                    if (outputObj == null)
                    {
                        error = "Worker.PeekOutput() returned null.";
                        return false;
                    }

                    if (!TryReadFirstFloat(api, outputObj, out float rawScore, out clonedOutput))
                    {
                        error = "Failed to read scalar output from Sentis tensor.";
                        return false;
                    }

                    score = rawScore;
                    return true;
                }
            }
            catch (Exception ex)
            {
                error = ex.InnerException != null ? ex.InnerException.Message : ex.Message;
                return false;
            }
            finally
            {
                SafeDispose(clonedOutput);
                if (tempTensors != null)
                {
                    for (int i = 0; i < tempTensors.Count; i++)
                    {
                        SafeDispose(tempTensors[i]);
                    }
                }
            }
        }

        public void Unload()
        {
            lock (_sync)
            {
                IDisposable oldWorker = _worker;
                _worker = null;
                _loadedUrl = string.Empty;
                _inputs = Array.Empty<CachedInputInfo>();
                SafeDispose(oldWorker);
            }
        }

        public void Dispose()
        {
            lock (_sync)
            {
                if (_disposed)
                {
                    return;
                }
                _disposed = true;
                IDisposable oldWorker = _worker;
                _worker = null;
                _loadedUrl = string.Empty;
                _inputs = Array.Empty<CachedInputInfo>();
                SafeDispose(oldWorker);
            }
        }

        private static bool IsSingleVector5Input(in CachedInputInfo input, in AdPropensityFeatures features)
        {
            if (input.IsVector5)
            {
                return true;
            }

            // If the single input does not match one of the 5 named scalar features, treat it as a 5-feature vector.
            return !features.TryGetFeatureByName(input.Name, out _, out _);
        }

        private static void FillVector5Buffer(in AdPropensityFeatures features, float[] target)
        {
            target[0] = (float)features.InterstitialAdCount;
            target[1] = (float)features.InterstitialQuitCount;
            target[2] = (float)features.CompletedSessionCount;
            target[3] = features.HasMedianActiveSeconds ? (float)features.HistoricalMedianActiveSeconds : float.NaN;
            target[4] = features.HasMedianEventAddPerMinute ? (float)features.HistoricalMedianEventAddPerMinute : float.NaN;
        }

        private static object CreateVector5Shape(ResolvedSentisApi api, in CachedInputInfo info)
        {
            if (info.Rank == 1 && api.TensorShapeCtor1 != null)
            {
                return api.TensorShapeCtor1.Invoke(new object[] { 5 });
            }

            if (api.TensorShapeCtor2 != null)
            {
                return api.TensorShapeCtor2.Invoke(new object[] { 1, 5 });
            }

            return api.TensorShapeCtorParams.Invoke(new object[] { new int[] { 1, 5 } });
        }

        private static object CreateScalarShape(ResolvedSentisApi api, in CachedInputInfo info)
        {
            if (info.Rank == 2 && api.TensorShapeCtor2 != null)
            {
                return api.TensorShapeCtor2.Invoke(new object[] { 1, 1 });
            }

            if (api.TensorShapeCtor1 != null)
            {
                return api.TensorShapeCtor1.Invoke(new object[] { 1 });
            }

            return api.TensorShapeCtorParams.Invoke(new object[] { new int[] { 1 } });
        }

        private static void InvokeZeroInputSchedule(ResolvedSentisApi api, object worker)
        {
            if (api.WorkerScheduleZero != null)
            {
                api.WorkerScheduleZero.Invoke(worker, Array.Empty<object>());
                return;
            }

            if (api.WorkerScheduleArray != null)
            {
                Array emptyTensors = Array.CreateInstance(api.TensorBaseType, 0);
                api.WorkerScheduleArray.Invoke(worker, new object[] { emptyTensors });
                return;
            }

            if (api.WorkerExecuteZero != null)
            {
                api.WorkerExecuteZero.Invoke(worker, Array.Empty<object>());
                return;
            }

            throw new InvalidOperationException("No zero-input Schedule/Execute method found on Sentis worker.");
        }

        private static void InvokeSingleInputSchedule(ResolvedSentisApi api, object worker, string inputName, object tensor)
        {
            if (api.IsSentis2Api)
            {
                if (api.WorkerSetInput != null && !string.IsNullOrEmpty(inputName))
                {
                    api.WorkerSetInput.Invoke(worker, new object[] { inputName, tensor });
                    InvokeZeroInputSchedule(api, worker);
                    return;
                }

                if (api.WorkerScheduleOne != null)
                {
                    api.WorkerScheduleOne.Invoke(worker, new object[] { tensor });
                    return;
                }

                if (api.WorkerScheduleArray != null)
                {
                    Array arr = Array.CreateInstance(api.TensorBaseType, 1);
                    arr.SetValue(tensor, 0);
                    api.WorkerScheduleArray.Invoke(worker, new object[] { arr });
                    return;
                }
            }
            else if (api.WorkerExecuteOne != null)
            {
                api.WorkerExecuteOne.Invoke(worker, new object[] { tensor });
                return;
            }

            throw new InvalidOperationException("No single-input Schedule/Execute method found on Sentis worker.");
        }

        private static void InvokeDictExecute(ResolvedSentisApi api, object worker, Dictionary<string, object> namedTensors)
        {
            if (api.WorkerExecuteDict == null)
            {
                throw new InvalidOperationException("No dictionary Execute method found on Sentis 1.x worker.");
            }

            Type dictType = typeof(Dictionary<,>).MakeGenericType(typeof(string), api.TensorBaseType);
            IDictionary typedDict = (IDictionary)Activator.CreateInstance(dictType);
            foreach (KeyValuePair<string, object> kv in namedTensors)
            {
                typedDict[kv.Key] = kv.Value;
            }

            api.WorkerExecuteDict.Invoke(worker, new object[] { typedDict });
        }

        private static bool TryReadFirstFloat(
            ResolvedSentisApi api,
            object outputObj,
            out float value,
            out IDisposable clonedOutput)
        {
            value = 0f;
            clonedOutput = null;

            object readable = outputObj;
            if (api.TensorReadbackAndClone != null)
            {
                object clone = api.TensorReadbackAndClone.Invoke(outputObj, Array.Empty<object>());
                if (clone != null)
                {
                    readable = clone;
                    clonedOutput = clone as IDisposable;
                }
            }
            else if (api.TensorMakeReadable != null)
            {
                api.TensorMakeReadable.Invoke(outputObj, Array.Empty<object>());
            }

            if (api.TensorDownloadToArray != null)
            {
                float[] data = api.TensorDownloadToArray.Invoke(readable, Array.Empty<object>()) as float[];
                if (data != null && data.Length > 0)
                {
                    value = data[0];
                    return true;
                }
            }

            if (api.TensorCompleteAndDownload != null)
            {
                float[] data = api.TensorCompleteAndDownload.Invoke(readable, Array.Empty<object>()) as float[];
                if (data != null && data.Length > 0)
                {
                    value = data[0];
                    return true;
                }
            }

            if (api.TensorToReadOnlyArray != null)
            {
                float[] data = api.TensorToReadOnlyArray.Invoke(readable, Array.Empty<object>()) as float[];
                if (data != null && data.Length > 0)
                {
                    value = data[0];
                    return true;
                }
            }

            // Last-resort indexer fallback (e.g. tensor[0] on Tensor<float> / TensorFloat)
            PropertyInfo indexer = readable.GetType().GetProperty("Item", new Type[] { typeof(int) });
            if (indexer != null)
            {
                object item = indexer.GetValue(readable, new object[] { 0 });
                if (item is float f)
                {
                    value = f;
                    return true;
                }
            }

            return false;
        }

        private static CachedInputInfo[] ExtractInputs(ResolvedSentisApi api, object model)
        {
            object inputsObj = api.ModelInputsProp != null
                ? api.ModelInputsProp.GetValue(model, null)
                : (api.ModelInputsField != null ? api.ModelInputsField.GetValue(model) : null);

            IList list = inputsObj as IList;
            if (list == null || list.Count == 0)
            {
                return Array.Empty<CachedInputInfo>();
            }

            CachedInputInfo[] result = new CachedInputInfo[list.Count];
            for (int i = 0; i < list.Count; i++)
            {
                object item = list[i];
                if (item == null) continue;
                Type itemType = item.GetType();
                string name = ReadStringMember(item, itemType, "name") ?? string.Empty;
                CachedInputInfo info = new CachedInputInfo { Name = name, Rank = 1, Dim0 = 1, Dim1 = 0 };

                object shapeObj = ReadMember(item, itemType, "shape");
                if (shapeObj != null)
                {
                    string shapeStr = shapeObj.ToString() ?? string.Empty;
                    if (shapeStr.IndexOf("5", StringComparison.Ordinal) >= 0)
                    {
                        info.IsVector5 = true;
                        info.Rank = shapeStr.IndexOf(",", StringComparison.Ordinal) >= 0 ? 2 : 1;
                    }
                    else if (shapeStr.IndexOf(",", StringComparison.Ordinal) >= 0)
                    {
                        info.Rank = 2;
                    }
                }

                result[i] = info;
            }

            return result;
        }

        private static object ReadMember(object obj, Type type, string memberName)
        {
            PropertyInfo prop = type.GetProperty(memberName, BindingFlags.Public | BindingFlags.Instance);
            if (prop != null) return prop.GetValue(obj, null);
            FieldInfo field = type.GetField(memberName, BindingFlags.Public | BindingFlags.Instance);
            if (field != null) return field.GetValue(obj);
            return null;
        }

        private static string ReadStringMember(object obj, Type type, string memberName)
        {
            return ReadMember(obj, type, memberName) as string;
        }

        private static ResolvedSentisApi GetOrResolveApi()
        {
            if (s_apiResolved)
            {
                return s_api;
            }

            lock (ApiInitLock)
            {
                if (s_apiResolved)
                {
                    return s_api;
                }

                s_api = TryResolveNamespace("Unity.InferenceEngine", "Unity.InferenceEngine")
                    ?? TryResolveNamespace("Unity.Sentis", "Unity.Sentis")
                    ?? new ResolvedSentisApi { IsAvailable = false };
                s_apiResolved = true;
                return s_api;
            }
        }

        private static ResolvedSentisApi TryResolveNamespace(string ns, string assemblyName)
        {
            try
            {
                Type modelLoaderType = FindType(ns + ".ModelLoader", assemblyName);
                Type modelType = FindType(ns + ".Model", assemblyName);
                Type backendType = FindType(ns + ".BackendType", assemblyName);
                Type tensorShapeType = FindType(ns + ".TensorShape", assemblyName);
                Type tensorBaseType = FindType(ns + ".Tensor", assemblyName);

                if (modelLoaderType == null || modelType == null || backendType == null || tensorShapeType == null || tensorBaseType == null)
                {
                    return null;
                }

                MethodInfo loadStream = modelLoaderType.GetMethod(
                    "Load",
                    BindingFlags.Public | BindingFlags.Static,
                    null,
                    new Type[] { typeof(Stream) },
                    null);
                if (loadStream == null)
                {
                    return null;
                }

                object cpuBackend = Enum.Parse(backendType, "CPU");
                Type tensorFloatType = null;
                Type genericTensor = FindType(ns + ".Tensor`1", assemblyName);
                if (genericTensor != null)
                {
                    tensorFloatType = genericTensor.MakeGenericType(typeof(float));
                }
                else
                {
                    tensorFloatType = FindType(ns + ".TensorFloat", assemblyName);
                }

                if (tensorFloatType == null)
                {
                    return null;
                }

                ConstructorInfo tensorFloatCtor = tensorFloatType.GetConstructor(new Type[] { tensorShapeType, typeof(float[]) });
                if (tensorFloatCtor == null)
                {
                    return null;
                }

                ResolvedSentisApi api = new ResolvedSentisApi
                {
                    ModelLoaderLoadStream = loadStream,
                    ModelInputsProp = modelType.GetProperty("inputs", BindingFlags.Public | BindingFlags.Instance),
                    ModelInputsField = modelType.GetField("inputs", BindingFlags.Public | BindingFlags.Instance),
                    CpuBackendValue = cpuBackend,
                    TensorBaseType = tensorBaseType,
                    TensorFloatType = tensorFloatType,
                    TensorShapeCtor1 = tensorShapeType.GetConstructor(new Type[] { typeof(int) }),
                    TensorShapeCtor2 = tensorShapeType.GetConstructor(new Type[] { typeof(int), typeof(int) }),
                    TensorShapeCtorParams = tensorShapeType.GetConstructor(new Type[] { typeof(int[]) }),
                    TensorFloatCtorShapeData = tensorFloatCtor,
                    TensorReadbackAndClone = tensorFloatType.GetMethod("ReadbackAndClone", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null),
                    TensorDownloadToArray = tensorFloatType.GetMethod("DownloadToArray", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null),
                    TensorMakeReadable = tensorFloatType.GetMethod("MakeReadable", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null),
                    TensorCompleteAndDownload = tensorFloatType.GetMethod("CompleteOperationsAndDownload", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null),
                    TensorToReadOnlyArray = tensorFloatType.GetMethod("ToReadOnlyArray", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null)
                };

                // Prefer Sentis 2.x / Unity.InferenceEngine Worker(Model, BackendType)
                Type workerType = FindType(ns + ".Worker", assemblyName);
                if (workerType != null)
                {
                    ConstructorInfo workerCtor = workerType.GetConstructor(new Type[] { modelType, backendType });
                    MethodInfo peekOut = workerType.GetMethod("PeekOutput", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
                    if (workerCtor != null && peekOut != null)
                    {
                        api.IsSentis2Api = true;
                        api.WorkerCtor = workerCtor;
                        api.WorkerPeekOutput = peekOut;
                        api.WorkerSetInput = workerType.GetMethod("SetInput", BindingFlags.Public | BindingFlags.Instance, null, new Type[] { typeof(string), tensorBaseType }, null);
                        api.WorkerScheduleZero = workerType.GetMethod("Schedule", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
                        api.WorkerScheduleOne = workerType.GetMethod("Schedule", BindingFlags.Public | BindingFlags.Instance, null, new Type[] { tensorBaseType }, null);
                        api.WorkerScheduleArray = workerType.GetMethod("Schedule", BindingFlags.Public | BindingFlags.Instance, null, new Type[] { tensorBaseType.MakeArrayType() }, null);
                        api.IsAvailable = true;
                        return api;
                    }
                }

                // Fallback: Sentis 1.x WorkerFactory.CreateWorker(BackendType, Model)
                Type workerFactoryType = FindType(ns + ".WorkerFactory", assemblyName);
                Type iWorkerType = FindType(ns + ".IWorker", assemblyName);
                if (workerFactoryType != null && iWorkerType != null)
                {
                    MethodInfo createWorker = workerFactoryType.GetMethod(
                        "CreateWorker",
                        BindingFlags.Public | BindingFlags.Static,
                        null,
                        new Type[] { backendType, modelType },
                        null);
                    MethodInfo peekOut = iWorkerType.GetMethod("PeekOutput", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
                    if (createWorker != null && peekOut != null)
                    {
                        api.IsSentis2Api = false;
                        api.WorkerFactoryCreate = createWorker;
                        api.WorkerPeekOutput = peekOut;
                        api.WorkerExecuteZero = iWorkerType.GetMethod("Execute", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
                        api.WorkerExecuteOne = iWorkerType.GetMethod("Execute", BindingFlags.Public | BindingFlags.Instance, null, new Type[] { tensorBaseType }, null);
                        Type dictType = typeof(IDictionary<,>).MakeGenericType(typeof(string), tensorBaseType);
                        api.WorkerExecuteDict = iWorkerType.GetMethod("Execute", BindingFlags.Public | BindingFlags.Instance, null, new Type[] { dictType }, null);
                        api.IsAvailable = true;
                        return api;
                    }
                }

                return null;
            }
            catch
            {
                return null;
            }
        }

        private static Type FindType(string fullName, string assemblyName)
        {
            Type t = Type.GetType(fullName + ", " + assemblyName, throwOnError: false);
            if (t != null)
            {
                return t;
            }

            Assembly[] loaded = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < loaded.Length; i++)
            {
                t = loaded[i].GetType(fullName, throwOnError: false);
                if (t != null)
                {
                    return t;
                }
            }

            return null;
        }

        private static void TrackDisposable(ref List<IDisposable> list, object obj)
        {
            if (obj is IDisposable disp)
            {
                if (list == null)
                {
                    list = new List<IDisposable>(6);
                }
                list.Add(disp);
            }
        }

        private static void SafeDispose(IDisposable disposable)
        {
            if (disposable == null) return;
            try { disposable.Dispose(); } catch { }
        }
    }
}
