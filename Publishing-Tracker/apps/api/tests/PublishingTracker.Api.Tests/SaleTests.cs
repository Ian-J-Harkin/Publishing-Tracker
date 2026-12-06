using System;
using PublishingTracker.Domain.Constants;
using PublishingTracker.Domain.Entities;
using Xunit;

namespace PublishingTracker.Api.Tests
{
    public class SaleTests
    {
        [Fact]
        public void Create_WithRoyaltyGreaterThanZero_UsesQuantityTimesRoyaltyAsRevenue()
        {
            var sale = Sale.Create(
                bookId: 1, platformId: 1, saleDate: DateTime.UtcNow,
                quantity: 10, unitPrice: 9.99m, royalty: 2.50m, platformCommissionRate: 0.3m);

            Assert.Equal(25.00m, sale.Revenue);
        }

        [Fact]
        public void Create_WithZeroRoyalty_FallsBackToQuantityTimesUnitPriceAsRevenue()
        {
            var sale = Sale.Create(
                bookId: 1, platformId: 1, saleDate: DateTime.UtcNow,
                quantity: 10, unitPrice: 9.99m, royalty: 0m, platformCommissionRate: 0.3m);

            Assert.Equal(99.90m, sale.Revenue);
        }

        [Fact]
        public void Create_WithExplicitRevenue_OverridesBothCalculatedPaths()
        {
            var sale = Sale.Create(
                bookId: 1, platformId: 1, saleDate: DateTime.UtcNow,
                quantity: 10, unitPrice: 9.99m, royalty: 2.50m, platformCommissionRate: 0.3m,
                revenue: 123.45m);

            Assert.Equal(123.45m, sale.Revenue);
        }

        [Fact]
        public void Create_ComputesBaseCurrencyRevenueAndRoyalty_AsOriginalTimesExchangeRate()
        {
            var sale = Sale.Create(
                bookId: 1, platformId: 1, saleDate: DateTime.UtcNow,
                quantity: 10, unitPrice: 9.99m, royalty: 2.50m, platformCommissionRate: 0.3m,
                exchangeRate: 0.92m);

            Assert.Equal(25.00m, sale.Revenue);
            Assert.Equal(25.00m * 0.92m, sale.BaseCurrencyRevenue);
            Assert.Equal(2.50m * 0.92m, sale.BaseCurrencyRoyalty);
        }

        [Fact]
        public void Create_WithoutExchangeRate_DefaultsToNoConversionRate()
        {
            var sale = Sale.Create(
                bookId: 1, platformId: 1, saleDate: DateTime.UtcNow,
                quantity: 10, unitPrice: 9.99m, royalty: 2.50m, platformCommissionRate: 0.3m);

            Assert.Equal(CurrencyConstants.NoConversionRate, sale.ExchangeRate);
            Assert.Equal(sale.Revenue, sale.BaseCurrencyRevenue);
        }

        [Fact]
        public void Create_WithoutCurrency_DefaultsToConfiguredDefaultCurrency()
        {
            var sale = Sale.Create(
                bookId: 1, platformId: 1, saleDate: DateTime.UtcNow,
                quantity: 10, unitPrice: 9.99m, royalty: 2.50m, platformCommissionRate: 0.3m);

            Assert.Equal(CurrencyConstants.DefaultCurrency, sale.Currency);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-1)]
        public void Create_WithNonPositiveQuantity_ThrowsArgumentException(int quantity)
        {
            Assert.Throws<ArgumentException>(() => Sale.Create(
                bookId: 1, platformId: 1, saleDate: DateTime.UtcNow,
                quantity: quantity, unitPrice: 9.99m, royalty: 2.50m, platformCommissionRate: 0.3m));
        }

        [Fact]
        public void Create_WithNegativeUnitPrice_ThrowsArgumentException()
        {
            Assert.Throws<ArgumentException>(() => Sale.Create(
                bookId: 1, platformId: 1, saleDate: DateTime.UtcNow,
                quantity: 10, unitPrice: -0.01m, royalty: 2.50m, platformCommissionRate: 0.3m));
        }

        [Fact]
        public void Create_WithNegativeRoyalty_ThrowsArgumentException()
        {
            Assert.Throws<ArgumentException>(() => Sale.Create(
                bookId: 1, platformId: 1, saleDate: DateTime.UtcNow,
                quantity: 10, unitPrice: 9.99m, royalty: -0.01m, platformCommissionRate: 0.3m));
        }

        [Fact]
        public void Create_WithNegativeCommissionRate_ThrowsArgumentException()
        {
            Assert.Throws<ArgumentException>(() => Sale.Create(
                bookId: 1, platformId: 1, saleDate: DateTime.UtcNow,
                quantity: 10, unitPrice: 9.99m, royalty: 2.50m, platformCommissionRate: -0.01m));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-1)]
        public void Create_WithNonPositiveExchangeRate_ThrowsArgumentException(int exchangeRate)
        {
            Assert.Throws<ArgumentException>(() => Sale.Create(
                bookId: 1, platformId: 1, saleDate: DateTime.UtcNow,
                quantity: 10, unitPrice: 9.99m, royalty: 2.50m, platformCommissionRate: 0.3m,
                exchangeRate: exchangeRate));
        }

        [Fact]
        public void Create_WithUtcSaleDate_PreservesKindAndValue()
        {
            var utcDate = new DateTime(2026, 3, 15, 0, 0, 0, DateTimeKind.Utc);

            var sale = Sale.Create(
                bookId: 1, platformId: 1, saleDate: utcDate,
                quantity: 1, unitPrice: 1m, royalty: 0m, platformCommissionRate: 0m);

            Assert.Equal(DateTimeKind.Utc, sale.SaleDate.Kind);
            Assert.Equal(utcDate, sale.SaleDate);
        }

        [Fact]
        public void Create_WithUnspecifiedSaleDate_IsTreatedAsUtcWithoutShiftingTheValue()
        {
            var unspecifiedDate = new DateTime(2026, 3, 15, 12, 0, 0, DateTimeKind.Unspecified);

            var sale = Sale.Create(
                bookId: 1, platformId: 1, saleDate: unspecifiedDate,
                quantity: 1, unitPrice: 1m, royalty: 0m, platformCommissionRate: 0m);

            Assert.Equal(DateTimeKind.Utc, sale.SaleDate.Kind);
            Assert.Equal(unspecifiedDate.Ticks, sale.SaleDate.Ticks);
        }

        [Fact]
        public void Create_WithLocalSaleDate_ConvertsToUtc()
        {
            var localDate = new DateTime(2026, 3, 15, 12, 0, 0, DateTimeKind.Local);

            var sale = Sale.Create(
                bookId: 1, platformId: 1, saleDate: localDate,
                quantity: 1, unitPrice: 1m, royalty: 0m, platformCommissionRate: 0m);

            Assert.Equal(DateTimeKind.Utc, sale.SaleDate.Kind);
            Assert.Equal(localDate.ToUniversalTime(), sale.SaleDate);
        }
    }
}
