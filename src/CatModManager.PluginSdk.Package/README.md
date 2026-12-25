# CatModManager.PluginSdk

What a plugin for [Cat Mod Manager](https://github.com/rael-g/CatModManager) is built with: the
contract (`ICmmPlugin`, `IPluginContext`), the controls that give it the look of the application, and
the behaviour shared with it.

A plugin is a .NET 10 class library that references this package and holds one public class that
implements `ICmmPlugin`. The name of the assembly is the id of the plugin and of its package.

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <Version>1.0.0</Version>
    <Authors>you</Authors>
    <Description>What it does.</Description>
    <AssemblyTitle>The name people see</AssemblyTitle>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="CatModManager.PluginSdk" Version="0.1.0" />
  </ItemGroup>
</Project>
```

`dotnet pack` gives the package Cat Mod Manager installs, or says what is missing.

While the version is 0.x, a new second number may break plugins and a new third number only adds. A
plugin built with 0.2.1 loads in 0.2.1 or later, and not in 0.3.
