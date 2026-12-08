using System.Text;
using EdgeLight.CameraSpike;

try
{
    Console.OutputEncoding = Encoding.UTF8;
}
catch (IOException)
{
    // Немає консолі (redirect без дескриптора) — не критично.
}

return await Cli.RunAsync(args).ConfigureAwait(false);
