import pytest

from cuwe_reader.testing import SyntheticExport, build_synthetic


@pytest.fixture
def synthetic() -> SyntheticExport:
    return build_synthetic()


@pytest.fixture
def export_dir(tmp_path, synthetic):
    return synthetic.write(tmp_path / "export.cuwe", as_dir=True)


@pytest.fixture
def export_zip(tmp_path, synthetic):
    return synthetic.write(tmp_path / "export.cuwe.zip")
