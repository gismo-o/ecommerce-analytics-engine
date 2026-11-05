using ECommerceAnalytics.Application.Retail;

namespace ECommerceAnalytics.UnitTests.Retail;

public sealed class RetailRulesTests
{
    [Theory]
    [InlineData("536365",6,2.55,"85123A",false,"sale")]
    [InlineData("C536365",-2,2.55,"85123A",false,"credit")]
    [InlineData("536365",6,2.55,"85123A",true,"duplicate")]
    [InlineData("536365",6,0,"85123A",false,"non_revenue")]
    [InlineData("A536365",6,2.55,"85123A",false,"adjustment")]
    [InlineData("536365",-6,2.55,"85123A",false,"adjustment")]
    [InlineData("C536365",6,2.55,"85123A",false,"adjustment")]
    [InlineData("536365",6,2.55,"POST",false,"non_merchandise")]
    [InlineData("536365",6,2.55,"gift_0001_20",false,"non_merchandise")]
    public void Classification_distinguishes_merchandise_credit_and_excluded_rows(string invoice,int quantity,decimal price,string sku,bool duplicate,string expected)
    {
        var line=new RetailSourceLine(2,invoice,sku,"Item",quantity,new(2011,1,1),price,null,"United Kingdom");
        Assert.Equal(expected,RetailRules.Classify(line,duplicate));
    }

    [Fact]
    public void Anonymous_sale_remains_eligible_for_revenue()
    {
        var line=new RetailSourceLine(2,"536365","85123A","Item",1,new(2011,1,1),10,null,"United Kingdom");
        Assert.Equal("sale",RetailRules.Classify(line,false));
    }

    [Theory]
    [InlineData(10,1,"new")]
    [InlineData(30,3,"loyal")]
    [InlineData(91,4,"at_risk")]
    [InlineData(40,2,"active")]
    public void Segments_use_dataset_relative_recency_not_todays_date(int recency,long frequency,string expected) =>
        Assert.Equal(expected,RetailRules.Segment(recency,frequency));
}
