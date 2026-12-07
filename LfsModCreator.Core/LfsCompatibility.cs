namespace LfsModCreator.Core;

public enum LfsCompatibilityState { Green, Yellow, Red, Gray }
public enum LfsRuleBasis { DocumentedLfsRequirement, TechnicalCheck, Heuristic, RequiresLfsEditor, WebsiteCriterion }

public sealed record LfsCompatibilityFinding(string Code,string Title,string Explanation,string Consequence,string Recommendation,string Severity,LfsRuleBasis Basis,string BasisDetail,string? ObjectId=null,string? ObjectName=null,string? Tool=null);
public sealed record LfsCompatibilityReport(string ProjectName,DateTimeOffset AnalyzedAt,LfsCompatibilityProfile Profile,LfsCompatibilityState State,string Summary,IReadOnlyList<LfsCompatibilityFinding> Findings,VehicleValidationReport TechnicalReport)
{
    public int Errors=>Findings.Count(f=>f.Severity=="Error");
    public int Warnings=>Findings.Count(f=>f.Severity=="Warning");
    public int Information=>Findings.Count(f=>f.Severity=="Information");
    public int Passed=>Findings.Count(f=>f.Severity=="Passed");
}

/// <summary>Compatibility presentation layered on the existing VehicleValidator; it does not certify LFS acceptance.</summary>
public static class LfsCompatibilityService
{
    public const string ModellerManual="https://www.lfs.net/ed_man/modeller.htm";
    public const string VehicleModRegulations="https://www.lfs.net/files/vehmods/regulations";

    public static async Task<LfsCompatibilityReport> AnalyzeAsync(LfsProjectDocument project,VehicleValidationSettings validationSettings,LfsPreparationSettings preparationSettings,IProgress<ValidationProgress>? progress=null,CancellationToken token=default)
    {
        ArgumentNullException.ThrowIfNull(project);ArgumentNullException.ThrowIfNull(validationSettings);ArgumentNullException.ThrowIfNull(preparationSettings);
        var technical=await VehicleValidator.AnalyzeAsync(project,validationSettings,progress,token).ConfigureAwait(false);token.ThrowIfCancellationRequested();
        return Build(project,preparationSettings,technical);
    }

    public static LfsCompatibilityReport Build(LfsProjectDocument project,LfsPreparationSettings prep,VehicleValidationReport technical)
    {
        var findings=new List<LfsCompatibilityFinding>();
        foreach(var issue in technical.Issues)
        {
            var severity=issue.IsIgnored||issue.IsResolved?"Information":issue.Severity.ToString();
            var basis=issue.Code switch{"INVERTED_NORMALS" or "OUTSIDE_PROFILE_BOUNDS" or "EXTREME_SCALE" or "DISCONNECTED_GEOMETRY" or "LOD1_NOT_REDUCED" or "LOD2_NOT_REDUCED" or "LOD3_NOT_REDUCED"=>LfsRuleBasis.Heuristic,_=>LfsRuleBasis.TechnicalCheck};
            var (title,consequence,recommendation,tool)=Advice(issue);
            findings.Add(new(issue.Code,title,issue.Message,consequence,recommendation,severity,basis,basis==LfsRuleBasis.Heuristic?"Configurable geometry/validation heuristic; not an official LFS limit.":"LFS Mod Creator validation check.",issue.ObjectId,issue.ObjectName,tool));
        }

        if(project.Scene.Objects.Count==0)
            findings.Add(new("SCENE_EMPTY","No model data","The scene has no mesh objects to analyze.","Compatibility cannot be assessed.","Import an OBJ or FBX model.","Information",LfsRuleBasis.TechnicalCheck,"Current project scene."));
        else
        {
            var required=prep.CompatibilityProfile==LfsCompatibilityProfile.CompleteMod
                ?new[]{LfsLodRole.VisualLod1,LfsLodRole.ShadowDistanceLod2,LfsLodRole.PhysicsCollisionLod3}
                :new[]{LfsLodRole.VisualLod1,LfsLodRole.PhysicsCollisionLod3};
            foreach(var role in required)
            {
                if(!prep.ObjectLodRoles.Any(pair=>pair.Value==role&&project.Scene.Objects.Any(o=>o.Id==pair.Key&&o.TriangleIndices.Count>0)))
                {
                    var lod=role switch{LfsLodRole.VisualLod1=>"LOD1",LfsLodRole.ShadowDistanceLod2=>"LOD2",_=>prep.CompatibilityProfile==LfsCompatibilityProfile.WipTest?"collision mesh for WIP LOD2":"LOD3"};
                    findings.Add(new("LFS_"+lod.Replace(' ','_').ToUpperInvariant()+"_MISSING",$"{lod} is not assigned","No non-empty scene mesh is explicitly assigned to the {lod} role.","The selected LFS workflow requires this role before continuing.","Assign a mesh in LFS Preparation and verify its use in the official editor.","Error",LfsRuleBasis.DocumentedLfsRequirement,prep.CompatibilityProfile==LfsCompatibilityProfile.WipTest?"Official Modeller manual: WIP/test mods use LOD1 plus a collision mesh as LOD2.":"Official Modeller manual: complete mods usually use LOD1, LOD2 and LOD3."));
                }
            }
            findings.Add(new("LFS_MATERIAL_MAPPING_MANUAL","Material and texture mappings need review","OBJ import in the documented LFS Editor workflow does not import material or texture mappings.","A model can appear untextured or use different material setup after import.","Configure mappings and materials in the LFS Editor, even when OBJ has UVs or an MTL.","Warning",LfsRuleBasis.RequiresLfsEditor,"Official Modeller manual: OBJ import loads points and triangles; texture mappings and materials are not imported.",Tool:"Materials"));
            if(!prep.OrientationConfirmed)
                findings.Add(new("LFS_ORIENTATION_UNCONFIRMED","Orientation and scale need confirmation","The source forward axis, up axis, and unit-to-metre scale are export settings, not facts inferred from the mesh.","The exported model may face the wrong direction or have the wrong size.","Preview the model, confirm its front and vertical axis, and confirm the source unit in LFS Preparation.","Warning",LfsRuleBasis.DocumentedLfsRequirement,"Official Modeller manual: LFS uses metres, Y forward and Z up.",Tool:"LFS Preparation"));
            else findings.Add(new("LFS_EXPORT_ORIENTATION_CONFIRMED","Export orientation configured","The user confirmed source orientation and units for the intermediate export.","This confirms settings only; it is not an LFS Editor import test.","Check the imported orientation and scale in the official editor.","Information",LfsRuleBasis.TechnicalCheck,"User-confirmed LFS Mod Creator export settings."));
            if(prep.CompatibilityProfile==LfsCompatibilityProfile.WipTest)
                findings.Add(new("LFS_WIP_PROFILE","WIP/test profile selected","The WIP profile checks for a main visual mesh and a collision mesh.","The official editor still needs the collision mesh assigned as WIP LOD2.","Confirm the WIP LOD2 assignment manually in the LFS Editor.","Information",LfsRuleBasis.DocumentedLfsRequirement,"Official Modeller manual: WIP/test mods use two LODs."));
        }

        var distinct=findings.GroupBy(f=>(f.Code,f.ObjectId,f.ObjectName)).Select(g=>g.First()).ToArray();
        var state=project.Scene.Objects.Count==0?LfsCompatibilityState.Gray:distinct.Any(f=>f.Severity=="Error")?LfsCompatibilityState.Red:distinct.Any(f=>f.Severity=="Warning")?LfsCompatibilityState.Yellow:LfsCompatibilityState.Green;
        var manualCount=distinct.Count(f=>f.Basis==LfsRuleBasis.RequiresLfsEditor||f.Basis==LfsRuleBasis.WebsiteCriterion);
        var summary=state switch
        {
            LfsCompatibilityState.Red=>$"There are {distinct.Count(f=>f.Severity=="Error")} blocking findings for the selected preparation profile. Correct or review them before continuing.",
            LfsCompatibilityState.Yellow=>$"The model can continue to preparation with warnings. {manualCount} item(s) still require review in the LFS Editor.",
            LfsCompatibilityState.Green=>"No blocking findings were detected by the available checks. This is not approval by LFS or confirmation of publication readiness.",
            _=>"Analysis is incomplete because there is not enough scene data. Import a model and analyze again."
        };
        return new(project.Name,DateTimeOffset.UtcNow,prep.CompatibilityProfile,state,summary,distinct,technical);
    }

    private static (string Title,string Consequence,string Recommendation,string? Tool) Advice(ValidationIssue issue)
    {
        var code=issue.Code;
        if(code is "DEGENERATE_FACES" or "EMPTY_MESH")return("Invalid or empty geometry","The affected mesh may export incorrectly or be ignored.","Open Mesh Repair and inspect the affected mesh.","Geometry");
        if(code is "INVALID_NORMALS" or "INVERTED_NORMALS")return("Normals need review","Lighting may look incorrect in the target editor.","Recalculate or inspect normals in Mesh Repair.","Geometry");
        if(code.StartsWith("UV_",StringComparison.Ordinal)||code=="UV_MISSING")return("UV coordinates need review","UV data may not describe the intended texture layout.","Inspect this object in UV Inspector. LFS mapping must still be set in its editor.","UV Mapping");
        if(code.StartsWith("TEXTURE_",StringComparison.Ordinal)||code=="PROJECT_ASSET_MISSING")return("Texture or asset unavailable","An image may be missing from the preparation package.","Relink the image or collect project assets, then analyze again.","Materials");
        if(code.StartsWith("LOD",StringComparison.Ordinal)||code=="LOD_INTERNAL_ONLY")return("Internal LOD needs review","Creator LOD labels are not proof of LFS runtime assignments.","Assign LOD roles in LFS Preparation and confirm them in the official editor.","LOD");
        if(code.Contains("TRANSFORM",StringComparison.Ordinal)||code.Contains("SCALE",StringComparison.Ordinal))return("Transform or scale needs review","The model may be exported at an unexpected size or orientation.","Confirm units and orientation in LFS Preparation; apply transforms only after reviewing the preview.","LFS Preparation");
        if(code.Contains("MATERIAL",StringComparison.Ordinal)||code.Contains("TEXTURE",StringComparison.Ordinal))return("Material setup needs review","Material assignment may differ after OBJ import.","Inspect materials and textures in the existing material tools and LFS Editor.","Materials");
        return(issue.Severity==ValidationSeverity.Passed?"Check passed":issue.Code.Replace('_',' '),"This check did not establish official LFS acceptance.","Review the finding and use the related tool if needed.",issue.Category.ToString());
    }
}
