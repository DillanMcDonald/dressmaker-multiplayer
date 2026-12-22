// Writes reference-only copies of assemblies: same public/private metadata, every method body replaced by "throw null".
using Mono.Cecil;
using Mono.Cecil.Cil;

var (inDir, outDir) = (args[0], args[1]);
Directory.CreateDirectory(outDir);
var resolver = new DefaultAssemblyResolver();
resolver.AddSearchDirectory(inDir);
foreach (var name in args.Skip(2))
{
    var src = Path.Combine(inDir, name);
    using var asm = AssemblyDefinition.ReadAssembly(src, new ReaderParameters { AssemblyResolver = resolver });
    foreach (var module in asm.Modules)
    {
        module.Resources.Clear();
        foreach (var type in module.GetTypes())
            foreach (var m in type.Methods.Where(m => m.HasBody))
            {
                var body = new MethodBody(m);
                var il = body.GetILProcessor();
                il.Emit(OpCodes.Ldnull);
                il.Emit(OpCodes.Throw);
                m.Body = body;
            }
    }
    asm.Write(Path.Combine(outDir, name));
    Console.WriteLine($"{name}: {new FileInfo(src).Length / 1024} KB -> {new FileInfo(Path.Combine(outDir, name)).Length / 1024} KB");
}
