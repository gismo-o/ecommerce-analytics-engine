# Geliştirme Standartları

## Branch Yönetimi

Ana geliştirme dalı `main` olacaktır. Yeni özellikler ve düzeltmeler ayrı branch'lerde geliştirilecektir.

Branch isimlendirme kuralları:

- `feature/issue-5-docker-setup`
- `fix/issue-12-query-error`
- `docs/issue-4-repository-standards`
- `chore/issue-8-dependencies`

Tamamlanan değişiklikler Pull Request üzerinden `main` dalına birleştirilecektir.

## Commit Mesajları

Commit mesajlarında Conventional Commits yaklaşımı kullanılacaktır.

| Tür        | Kullanım                                |
| ---------- | --------------------------------------- |
| `feat`     | Yeni özellik                            |
| `fix`      | Hata düzeltmesi                         |
| `docs`     | Dokümantasyon                           |
| `refactor` | Davranışı değiştirmeyen kod düzenlemesi |
| `test`     | Test ekleme veya güncelleme             |
| `perf`     | Performans iyileştirmesi                |
| `chore`    | Kurulum, yapılandırma ve bakım          |
| `ci`       | CI/CD değişiklikleri                    |

Örnekler:

- `feat: add revenue analytics endpoint`
- `perf: optimize product ranking query`
- `test: add revenue service unit tests`
- `docs: update architecture guide`

## Pull Request Kuralları

- Her Pull Request belirli bir Issue ile ilişkilendirilmelidir.
- Yapılan değişiklikler kısa ve anlaşılır şekilde açıklanmalıdır.
- Kod derlenmeli ve ilgili testler başarılı olmalıdır.
- Gerektiğinde dokümantasyon güncellenmelidir.

## Kod Standartları

- C# sınıf ve metot isimlerinde PascalCase kullanılacaktır.
- Yerel değişkenlerde camelCase kullanılacaktır.
- Asenkron metot isimleri `Async` ile bitecektir.
- Katmanlar arasındaki bağımlılıklar mimari dokümantasyonuna uygun olacaktır.
- SQL sorgularında mümkün olduğunca parametreli sorgular kullanılacaktır.
- Hassas bilgiler kaynak koduna eklenmeyecektir.

## Dokümantasyon

Teknik açıklamalar Türkçe, kod ve teknik tanımlayıcılar İngilizce yazılacaktır.

Mimari değişiklikler gerektiğinde ADR dosyalarıyla belgelenecektir.
