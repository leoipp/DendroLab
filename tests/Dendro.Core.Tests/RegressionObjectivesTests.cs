using System.Text.Json.Nodes;
using Dendro.Core;
using Dendro.Core.Regression;
using Dendro.Core.Spreadsheets;

namespace Dendro.Core.Tests;

public sealed class RegressionObjectivesTests
{
    [Fact]
    public void DefaultRemainsOlsAndSelectedObjectivesProduceSeparateOriginalScaleMetrics()
    {
        var data = new DataTable(["Age", "Volume"]);
        for (int i = 1; i <= 80; i++)
        {
            double age = i;
            double observed = 12 + 2.2 * age + (i % 2 == 0 ? age * .06 : -age * .025);
            data.Add(age, observed);
        }
        var model = new RegressionFamily("Linear", "b0+b1*x", 2, "linear", 1);
        var engine = new RegressionEngine([model]);
        var headers = data.Rows[0].Select(value => value?.ToString() ?? "").ToArray();
        var rows = data.Rows.Skip(1);
        var chart = new JsonObject { ["x"] = "Age", ["y"] = "Volume" };

        var defaultFit = Assert.Single(engine.Generate(headers, rows, chart, 0).Chart["fits"]!.AsArray().OfType<JsonObject>());
        Assert.Equal("ols", defaultFit.S("objective_id"));
        Assert.Equal("QR polinomial", defaultFit.S("algorithm"));

        chart["fit_objectives"] = new JsonArray("ols", "wls", "relative", "log");
        chart["weight_exponent"] = 1.25;
        var fits = engine.Generate(headers, rows, chart, 0).Chart["fits"]!.AsArray().OfType<JsonObject>()
            .ToDictionary(fit => fit.S("objective_id"));
        Assert.Equal(4, fits.Count);
        Assert.All(fits.Values, fit =>
        {
            Assert.True(fit.B("converged"), $"{fit.S("objective_name")}: {fit.S("termination_reason")}");
            Assert.True(double.IsFinite(fit.N("r2")));
            Assert.True(double.IsFinite(fit.N("rmse")));
            Assert.True(double.IsFinite(fit.N("mae")));
            Assert.True(double.IsFinite(fit.N("bias")));
        });
        Assert.Null(fits["wls"]["aic"]);
        Assert.Null(fits["relative"]["bic"]);
        Assert.Equal(1.25, fits["wls"].N("weight_exponent"), 10);
        Assert.Equal(80d, fits["relative"].N("n"));
    }

    [Fact]
    public void RelativeAndLogObjectivesExcludeOutOfDomainValuesPerStratum()
    {
        var data = new DataTable(["Age", "Volume", "Stratum"]);
        for (int i = 1; i <= 40; i++) data.Add(i, 5 + i, i <= 20 ? "A" : "B");
        data.Add(41, 0d, "A");
        data.Add(42, -3d, "B");
        var chart = new JsonObject
        {
            ["x"] = "Age", ["y"] = "Volume", ["stratum"] = "Stratum",
            ["fit_objectives"] = new JsonArray("relative", "log"),
        };
        var model = new RegressionFamily("Linear", "b0+b1*x", 2, "linear", 1);
        var fits = new RegressionEngine([model])
            .Generate(data.Rows[0].Select(value => value?.ToString() ?? "").ToArray(), data.Rows.Skip(1), chart, 0)
            .Chart["fits"]!.AsArray().OfType<JsonObject>().ToArray();

        Assert.Equal(4, fits.Length);
        Assert.All(fits, fit =>
        {
            bool negativeRelativeValueIsValid = fit.S("objective_id") == "relative" && fit.S("group") == "B";
            Assert.Equal(negativeRelativeValueIsValid ? 0d : 1d, fit.N("invalid_objective_rows"));
            Assert.Equal(negativeRelativeValueIsValid ? 21d : 20d, fit.N("n"));
        });
        Assert.All(fits.Where(fit => fit.S("objective_id") == "log"), fit => Assert.Null(fit["aic"]));
    }

    [Fact]
    public void DirectProjectionFitsObservedFutureVolumeAndKeepsOtherInputsFixed()
    {
        var data = new DataTable(["I1", "I2", "Y1", "Y2"]);
        for (int i = 0; i < 90; i++)
        {
            double initialAge = 4 + i * .7;
            double futureAge = initialAge + .2 + (i % 7) * .25;
            double y1 = 30 + i * 3.2;
            double y2 = y1 * Math.Exp(.027 * (futureAge - initialAge));
            data.Add(initialAge, futureAge, y1, y2);
        }
        var chart = new JsonObject
        {
            ["x"] = "I1", ["x_variables"] = new JsonArray("I1"), ["y"] = "Y1",
            ["fit_objectives"] = new JsonArray("projection"),
            ["projection_i2"] = "I2", ["projection_y1"] = "Y1", ["projection_y2"] = "Y2",
        };
        var model = new RegressionFamily("Exponential", "b0*exp(b1*x)", 2, "exponential", 1);
        var fit = Assert.Single(new RegressionEngine([model])
            .Generate(data.Rows[0].Select(value => value?.ToString() ?? "").ToArray(), data.Rows.Skip(1), chart, 0)
            .Chart["fits"]!.AsArray().OfType<JsonObject>());

        Assert.True(fit.B("converged"), fit.S("termination_reason"));
        Assert.Equal("projection", fit.S("objective_id"));
        Assert.InRange(fit.N("b1"), .0269, .0271);
        Assert.True(fit.N("rmse") < 1e-8);
        Assert.Null(fit["aic"]);
        Assert.Null(fit["bic"]);
        Assert.True(fit.N("objective_evaluations") < 5_000);
    }

    [Fact]
    public void CustomMultivariateObjectivesFitEachStratumWithinEvaluationBudget()
    {
        var data = new DataTable(["Age", "Site", "Volume", "Stratum"]);
        for (int i = 0; i < 160; i++)
        {
            double age = 5 + i * .4;
            double site = 10 + (i * 17 % 43);
            double y = 24 + 1.15 * age + .72 * site + (i % 3 - 1) * .04;
            data.Add(age, site, y, i < 80 ? "A" : "B");
        }
        var chart = new JsonObject
        {
            ["x"] = "Age", ["x_variables"] = new JsonArray("Age", "Site"), ["y"] = "Volume",
            ["stratum"] = "Stratum", ["fit_objectives"] = new JsonArray("wls", "relative"),
            ["weight_exponent"] = 1.5,
        };
        var model = new RegressionFamily("Custom surface", "b0+b1*x1+b2*x2", 3, "custom_surface", 2);
        var fits = new RegressionEngine([model])
            .Generate(data.Rows[0].Select(value => value?.ToString() ?? "").ToArray(), data.Rows.Skip(1), chart, 0)
            .Chart["fits"]!.AsArray().OfType<JsonObject>().ToArray();

        Assert.Equal(4, fits.Length);
        Assert.All(fits, fit =>
        {
            Assert.True(fit.B("converged"), $"{fit.S("group")} · {fit.S("objective_id")}: {fit.S("termination_reason")}");
            Assert.Equal(80d, fit.N("n"));
            Assert.True(fit.N("objective_evaluations") < 1_000);
            Assert.Null(fit["aic"]);
            Assert.Null(fit["bic"]);
        });
    }
}
