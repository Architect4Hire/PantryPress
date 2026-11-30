using PantryPress.Domain.Modules.Recipes.Business;
using PantryPress.Domain.Modules.Recipes.Contracts;

namespace PantryPress.Tests.Recipes;

// PP5.13 (the PP4.6 hand-off): an empty group is kept while a draft is worked on, and the publish readiness check warns
// about it. The count is Recipes' own rule, pure: ingredient groups with no line and step groups with no step.
public sealed class RecipeEmptyGroupsTests
{
    [Fact]
    public void A_recipe_whose_groups_all_hold_something_has_none()
    {
        Assert.Equal(0, RecipePreviewer.EmptyGroups(RecipeRows.WorkingCopy(RecipeRows.New()).ToSnapshot()));
    }

    [Fact]
    public void Each_empty_ingredient_and_step_group_counts_once()
    {
        var snapshot = RecipeRows.WorkingCopy(RecipeRows.New()).ToSnapshot();
        var empty = snapshot with
        {
            IngredientGroups =
            [
                .. snapshot.IngredientGroups,
                new RecipeSnapshotIngredientGroup(new RecipeIngredientGroupId(Guid.NewGuid()), "For the glaze", []),
                new RecipeSnapshotIngredientGroup(new RecipeIngredientGroupId(Guid.NewGuid()), null, []),
            ],
            StepGroups = [.. snapshot.StepGroups, new RecipeSnapshotStepGroup(new RecipeStepGroupId(Guid.NewGuid()), "Glaze", [])],
        };

        Assert.Equal(3, RecipePreviewer.EmptyGroups(empty));
    }
}
