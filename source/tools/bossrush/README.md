# Boss Rush: suite privada R5

La suite compila los helpers reales del worktree. No ejecutar dentro de la carpeta del mod: copiar estos archivos a `product-builds/ans-bossrush/r5-bossrush/run/nested`, con el fixture existente `review4-bossrush/calamity` copiado a `r5-bossrush/calamity` (datos del usuario, no redistribuidos aqu?).

Desde esa copia: `dotnet run -c Release` y `powershell -NoProfile -File mutants.ps1`. Los mutantes modifican solamente copias privadas y guardan evidencia en `mutants/results.txt`, `M*.log` y `clean.log`; verificar que cada uno tenga aserciones fallidas y que no haya errores de compilaci?n. El runner conserva los 42 controles anteriores y a?ade M43 (congela los miembros ya restaurados durante la gracia) y M44 (convierte una desaparici?n parcial sin OnKill en muerte).

Program.cs incorpora las tres reproducciones INDEPENDENT de R4 y las 221 geometr?as independientes del revisor. La expectativa antigua que prohib?a observar durante toda la gracia se actualiza al contrato de R5; la protecci?n de llegadas pendientes se comprueba por separado, incluyendo da?o y muerte de un hermano ya restaurado. Tambi?n se verifica una muerte en el mismo tick de la huida y varios n?cleos del mismo tipo.
