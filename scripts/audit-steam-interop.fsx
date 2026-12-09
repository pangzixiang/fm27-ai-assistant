open System
open System.IO
open Mono.Cecil
// Run with dotnet fsi --reference:<BepInEx/core/Mono.Cecil.dll> audit-steam-interop.fsx
// <target BepInEx> <baseline BepInEx> <packaged managed assemblies ...>.
if fsi.CommandLineArgs.Length < 4 then failwith "Expected target BepInEx, baseline BepInEx and managed assemblies"
let root = Path.GetFullPath(fsi.CommandLineArgs.[1])
let baseline = Path.GetFullPath(fsi.CommandLineArgs.[2])
let libs dir = [for sub in ["interop"; "core"] do yield! Directory.GetFiles(Path.Combine(dir, sub), "*.dll") ]
let names = (libs root @ libs baseline) |> List.map Path.GetFileNameWithoutExtension |> Set.ofList
let resolver dir =
 let r = new DefaultAssemblyResolver()
 for path in [Path.Combine(dir,"interop"); Path.Combine(dir,"core"); Path.GetDirectoryName(typeof<int>.Assembly.Location)] do r.AddSearchDirectory(path)
 r
let r = resolver root
let old = resolver baseline
let read (file:string) = ModuleDefinition.ReadModule(file, ReaderParameters(AssemblyResolver=r))
let enumValues (t: TypeDefinition) = t.Fields |> Seq.filter (fun f -> f.IsLiteral) |> Seq.map (fun f -> f.Name,string f.Constant) |> Map.ofSeq
let mutable types = 0
let mutable members = 0
let mutable enums = 0
let errors = ResizeArray<string>()
let require condition message = if not condition then errors.Add(message)
let moduleOf asm = r.Resolve(AssemblyNameReference.Parse(asm)).MainModule
let binding = (moduleOf "SI.Bindable").GetType("SI.Bindable.Bindings")
for field in ["NativeMethodInfoPtr_Set_Public_Key_byref_ReadOnlySpan_1_Char_TypedValue_NodeFlags_SetFlags_0";
              "NativeMethodInfoPtr_Bind_Public_Key_byref_ReadOnlySpan_1_Char_Object_ValueChangedCallback_0"] do
 require (binding.Fields |> Seq.exists (fun f -> f.Name = field)) ("BIND " + field)
let translation = (moduleOf "SI.Core").GetType("SI.Translation.TranslationID")
require (translation.Methods |> Seq.exists (fun m -> (m.Name = "GetTranslatedString" || m.Name = "get_TranslatedString") &&
                                                       not m.IsStatic && m.Parameters.Count = 0 && m.ReturnType.FullName = "System.String")) "Translation getter"
let menuModule = moduleOf "FM.UI"
let menu = ["FM.UI.FMMenuOptionQuantiseAndMapEventContext"; "FMMenuOptionQuantiseAndMapEventContext"]
           |> List.map menuModule.GetType |> List.tryFind (isNull >> not)
match menu with
| None -> errors.Add("FM menu mapping event")
| Some ctx ->
 for prop in ["m_loadedDataCollection"; "m_dataCollection"; "m_menuOptionIDColumn"] do
  require (ctx.Properties |> Seq.exists (fun p -> p.Name = prop && not (isNull p.GetMethod))) ("FM menu property " + prop)

for file in fsi.CommandLineArgs.[3..] do
 use m = read file
 for t in m.GetTypeReferences() do
  if names.Contains t.Scope.Name then
   types <- types + 1
   try
    let d = t.Resolve()
    if isNull d then failwith "type missing"
    if d.IsEnum then
     enums <- enums + 1
     let original = old.Resolve(AssemblyNameReference.Parse(t.Scope.Name)).MainModule.GetType(d.FullName)
     if not (isNull original) then
      let current = enumValues d
      for KeyValue(key,value) in enumValues original do
       if current.TryFind key <> Some value then errors.Add(sprintf "ENUM %s.%s %s -> %A" t.FullName key value (current.TryFind key))
   with e -> errors.Add(sprintf "TYPE %s (%s)" t.FullName e.Message)
 for memberRef in m.GetMemberReferences() do
  if names.Contains memberRef.DeclaringType.Scope.Name then
   members <- members + 1
   try
    let d = memberRef.Resolve()
    if isNull d then failwith "missing signature"
   with e -> errors.Add(sprintf "MEMBER %s (%s)" memberRef.FullName e.Message)
printfn "Assemblies audited: %d, game/loader type references: %d, member references: %d, enum types: %d, unresolved: %d" (fsi.CommandLineArgs.Length-3) types members enums errors.Count
for e in errors do printfn "%s" e
if errors.Count>0 then exit 1
