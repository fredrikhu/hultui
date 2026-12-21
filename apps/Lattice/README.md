# Lattice

Architecture diagrams of .NET solutions, drawn from their built assemblies (plan 23 §1.1). Work in
progress: the reader and the views are built (step 6b), the app comes in step 6c.

- **`Lattice.Core`**: opens a `.slnx`, `.sln`, project, folder of DLLs or one DLL; finds each
  project's built assembly; reads every assembly's types and the references between them with
  `System.Reflection.Metadata`; and turns that into views — what is included, which namespaces are
  containers, what is collapsed, which kinds of reference are drawn. No HultUI reference; tested in
  `tests/Lattice.Tests`.

What it reads, and how it was measured on this repository: `docs/plans/23-diagrams-charts-and-two-apps.md`
§4.1 and §4.7.
