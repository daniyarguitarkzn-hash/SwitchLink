using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Diagnostics;
using Windows.Foundation;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace SwitchLink {
    internal static class LocalOcr {
        [ThreadStatic] static OcrEngine engine,englishEngine;

        // Use the OS WinMetadata contracts. No SDK, language downloads or external service.
        static T Wait<T>(IAsyncOperation<T> operation) {
            var clock=Stopwatch.StartNew();
            try {
                while(operation.Status==AsyncStatus.Started) {
                    if(clock.ElapsedMilliseconds>5000) {
                        operation.Cancel();
                        throw new TimeoutException("Таймаут OCR.");
                    }
                    Thread.Sleep(5);
                }
                return operation.GetResults();
            } finally { if(operation.Status!=AsyncStatus.Started) operation.Close(); }
        }
        internal static string[] Lines(byte[] encoded,bool english=false) {
            if(engine==null) engine=OcrEngine.TryCreateFromLanguage(new Language("ru"))
                ?? OcrEngine.TryCreateFromLanguage(new Language("en-US")) ?? OcrEngine.TryCreateFromUserProfileLanguages();
            if(engine==null) throw new InvalidOperationException("Не найден язык OCR Windows.");
            if(english && englishEngine==null)
                englishEngine=OcrEngine.TryCreateFromLanguage(new Language("en-US")) ?? engine;
            using(var stream=new InMemoryRandomAccessStream()) {
                using(var writer=new DataWriter(stream)) {
                    writer.WriteBytes(encoded);
                    Wait(writer.StoreAsync());
                    writer.DetachStream();
                }
                stream.Seek(0);
                var decoder=Wait(BitmapDecoder.CreateAsync(stream));
                using(var bitmap=Wait(decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8,BitmapAlphaMode.Ignore))) {
                    var result=Wait((english ? englishEngine : engine).RecognizeAsync(bitmap));
                    return result.Lines.Select(line=>line.Text.Trim()).Where(s=>s.Length>0).ToArray();
                }
            }
        }
    }
}
