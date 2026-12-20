using System.Diagnostics;
using System.Drawing.Imaging;
using System.Text.Json;

namespace WorKit;

// Explicit opt-in only. This path only takes generated fixtures, never screenshots,
// clipboard content, or prompts supplied by a real user.
internal static class AiVerification
{
    public static async Task<int> LifetimeAsync(string root)
    {
        if (!Path.IsPathFullyQualified(root) || !Path.GetFullPath(root).Split(Path.DirectorySeparatorChar).Contains(".work"))
            return 2;
        using var runner = Process.GetCurrentProcess();
        using var service = new AiService(root);
        await service.Initialization;
        if (!service.Status.Available || service.Loaded) return 3;
        var timer = Stopwatch.StartNew();
        var response = await service.CompleteAsync(new("只输出用户指定的代号。", "代号是 DEMO-632", MaxTokens: 24), default);
        if (response.Trim() != "DEMO-632" || !service.Loaded) return 4;
        Console.WriteLine($"DEMO real CPU text request, cold {timer.ElapsedMilliseconds}ms, runner {runner.WorkingSet64 >> 20} MiB");
        timer.Restart();
        while (service.Loaded && timer.Elapsed.TotalSeconds < 130) await Task.Delay(100);
        runner.Refresh();
        Console.WriteLine($"Production idle {timer.ElapsedMilliseconds}ms, loaded={service.Loaded}, runner {runner.WorkingSet64 >> 20} MiB");
        return timer.Elapsed.TotalSeconds >= 119 && !service.Loaded ? 0 : 5;
    }

    private sealed class Progress(Stopwatch timer) : IProgress<string>
    {
        public void Report(string state) => Console.WriteLine($"  +{timer.ElapsedMilliseconds}ms {state}");
    }

    public static async Task<int> RunAsync(string root, string folder, string[] names)
    {
        if (!Path.IsPathFullyQualified(root) || !root.Split(Path.DirectorySeparatorChar).Contains(".work")
            || !Path.IsPathFullyQualified(folder) || Directory.Exists(folder))
            throw new InvalidOperationException("Use an isolated .work profile and a fresh output folder.");
        Directory.CreateDirectory(folder);
        using var process = Process.GetCurrentProcess();
        long Memory()
        {
            process.Refresh();
            return process.WorkingSet64 / 1048576;
        }
        long initial = Memory();
        var engine = new LlamaEngine();
        var store = new ModelStore(root, AiService.Files);
        var timer = Stopwatch.StartNew();
        using var service = new AiService(store, engine, TimeSpan.FromSeconds(5), TimeSpan.FromMinutes(4));
        await service.Initialization;
        Console.WriteLine($"DEMO {service.ModelName} {service.ModelVersion}, {service.DownloadBytes} bytes, {Environment.OSVersion}, logical CPUs={Environment.ProcessorCount}");
        Console.WriteLine($"Before {initial} MiB, verification {timer.ElapsedMilliseconds} ms, now {Memory()} MiB, loaded={service.Loaded}: {service.Status.Message}");
        if (!service.Status.Available) return 2;
        int failures = 0;
        var data = AiSamples.Create(folder).ToArray();
        foreach (var (name, prompt, expected) in data)
        {
            if (names.Length > 0 && !names.Contains(name)) continue;
            string path = Path.Combine(folder, name);
            using var bitmap = new Bitmap(path + ".png");
            Console.WriteLine($"DEMO {name} {bitmap.Width}x{bitmap.Height} {prompt} EXPECT {expected}");
            File.WriteAllText(path + ".txt", prompt + Environment.NewLine + expected);
            timer.Restart();
            try
            {
                string json = await service.CompleteAsync(ChartGenerator.Request(bitmap, prompt), default, new Progress(timer));
                Console.WriteLine($"  response {timer.ElapsedMilliseconds} ms {json}");
                File.WriteAllText(path + ".json", json);
                var chart = ChartGenerator.Extract(json, bitmap, default);
                File.WriteAllText(path + "-checked.json", JsonSerializer.Serialize(chart, chart.GetType(),
                    new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
                using var rendered = ChartGenerator.Render(chart, default);
                rendered.Save(path + "-result.png", ImageFormat.Png);
                Console.WriteLine($"  rendered {rendered.Width}x{rendered.Height} in {timer.ElapsedMilliseconds} ms");
                if (AiExpectations.Matches(name, chart) &&
                    (name != "estimate" || rendered.GetPixel(rendered.Width - 130, 40).ToArgb() == Theme.Rose.ToArgb()))
                    Console.WriteLine("  PASS " + name);
                else { failures++; Console.WriteLine("  FAIL data " + name); }
            }
            catch (InvalidDataException ex)
            {
                bool ok = name is "blank" or "unscaled";
                if (!ok) failures++;
                Console.WriteLine($"  {(ok ? "PASS" : "FAIL")} {name} rejected {ex.Message}");
            }
            catch (Exception ex) { failures++; Console.WriteLine("  error " + ex.Message); }
            if (engine.ProcessId is int id)
            {
                using var child = Process.GetProcessById(id);
                Console.WriteLine($"  process {id} WS {child.WorkingSet64 >> 20} MiB peak {child.PeakWorkingSet64 >> 20} MiB, runner {Memory()} MiB");
            }
        }
        if (File.Exists(Path.Combine(folder, "sales-result.png")))
            await VerifyPromptAsync(service, folder);
        int? pid = engine.ProcessId;
        foreach (string code in new[] { "DEMO-783", "BLUE-921" })
        {
            timer.Restart();
            string reply = await service.CompleteAsync(new("只输出用户指定的代号，禁止解释。", $"代号是 {code}", MaxTokens: 24), default);
            Console.WriteLine($"Text {code} => {reply} in {timer.ElapsedMilliseconds} ms same PID={pid == engine.ProcessId}");
            if (code != reply.Trim() || pid != engine.ProcessId) failures++;
        }
        timer.Restart();
        while (service.Loaded && timer.ElapsedMilliseconds < 10000) await Task.Delay(100);
        bool alive = Process.GetProcessesByName("llama-server").Any(p => p.Id == pid);
        Console.WriteLine($"Test idle=5s after {timer.ElapsedMilliseconds} ms, loaded={service.Loaded}, child alive={alive}, runner {Memory()} MiB peak {process.PeakWorkingSet64 >> 20} MiB");
        return service.Loaded || alive ? 4 : failures;
    }

    // An actual window, instruction, model and PinForm, with an in-memory
    // clipboard sink so unattended runs cannot replace the user's clipboard.
    private static Task VerifyPromptAsync(AiService service, string folder)
    {
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                using var expected = new Bitmap(Path.Combine(folder, "sales-result.png"));
                foreach (bool enabled in new[] { true, false })
                {
                    int copies = 0, pins = 0;
                    using var form = new AiPrompt(new Bitmap(Path.Combine(folder, "sales.png")), new(0, 0, 640, 360),
                        (selection, prompt, token, progress) => ChartGenerator.GenerateAsync(service, selection, prompt, token, progress),
                        () => enabled, (image, bounds) =>
                        {
                            AiCaptureTests.RenderPin(image, Path.Combine(folder, "sales-pin.png"));
                            image.Dispose();
                            pins++;
                        }, () => 1, (image, _, _, _) =>
                        {
                            if (image.Size != expected.Size) throw new Exception("Wrong output dimensions");
                            for (int y = 0; y < expected.Height; y++)
                            for (int x = 0; x < expected.Width; x++)
                                if (image.GetPixel(x, y) != expected.GetPixel(x, y))
                                    throw new Exception("Wrong generated clipboard image");
                            copies++;
                            return Task.FromResult(true);
                        });
                    _ = form.Handle;
                    foreach (Control control in form.Controls) _ = control.Handle;
                    form.Controls.OfType<TextBox>().Single().Text = "弄成柱状图";
                    var submit = form.Controls.OfType<ActionButton>().Single(b => b.Primary);
                    typeof(ActionButton).GetMethod("OnClick", System.Reflection.BindingFlags.NonPublic |
                        System.Reflection.BindingFlags.Instance)!.Invoke(submit, [EventArgs.Empty]);
                    var timer = Stopwatch.StartNew();
                    while (!form.IsDisposed && !submit.Enabled && timer.Elapsed.TotalSeconds < 245)
                    {
                        Application.DoEvents();
                        Thread.Sleep(20);
                    }
                    if (copies != 1 || pins != (enabled ? 1 : 0) || !form.IsDisposed)
                        throw new Exception("Unexpected delivery count");
                    Console.WriteLine($"PASS real DEMO prompt to in-memory clipboard, all pixels identical, pins={pins}");
                }
                completed.SetResult();
            }
            catch (Exception error) { completed.SetException(error); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completed.Task;
    }
}
