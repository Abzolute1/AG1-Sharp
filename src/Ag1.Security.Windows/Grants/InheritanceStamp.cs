using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Ag1.Security.Windows.Grants;

/// <summary>
/// Windows can mark a legacy DACL as auto-inherited and append inherited copies of existing
/// allow entries. A stamp is a comparison only. No saved access rule is installed on the object.
/// </summary>
internal readonly record struct InheritanceStamp(bool Marked, string Fingerprint)
{
    private const ControlFlags Marker = ControlFlags.DiscretionaryAclAutoInherited;
    private const AccessControlSections Sections = AccessControlSections.Access | AccessControlSections.Owner;

    public static InheritanceStamp Of(RawSecurityDescriptor descriptor) =>
        new(descriptor.ControlFlags.HasFlag(Marker), Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(descriptor.GetSddlForm(Sections)))));

    public void Restore(SafeFileHandle handle, string name)
    {
        RawSecurityDescriptor live = ObjectAcl.Read(handle, name);
        if (live.Owner is null || live.DiscretionaryAcl is not { } list || live.ControlFlags.HasFlag(ControlFlags.DiscretionaryAclProtected))
        {
            return;
        }

        if (Of(live) == this)
        {
            return;
        }

        // Do not treat an added permission, a removed denial or an ownership change as our own.
        // The live descriptor, after the specific corrections, must match in full before we write.
        live.SetFlags(Marked ? live.ControlFlags | Marker : live.ControlFlags & ~Marker);
        if (!Matches(live, list))
        {
            if (!RemoveCopies(list) || !Matches(live, list))
            {
                return;
            }
        }

        ObjectAcl.Write(handle, name, live);
    }

    // For an unmarked object the kernel can report inherited entries without the
    // Inherited flag. Compare that representation too. Write the live entries unchanged.
    private bool Matches(RawSecurityDescriptor live, RawAcl list)
    {
        if (Of(live) == this)
        {
            return true;
        }

        if (Marked || list.Count == 0)
        {
            return false;
        }

        var legacy = new RawAcl(list.Revision, list.Count);
        foreach (GenericAce ace in list)
        {
            if (!ace.IsInherited)
            {
                return false;
            }

            GenericAce copy = ace.Copy();
            copy.AceFlags &= ~AceFlags.Inherited;
            legacy.InsertAce(legacy.Count, copy);
        }

        return Of(new RawSecurityDescriptor(live.ControlFlags, live.Owner, live.Group, live.SystemAcl, legacy)) == this;
    }

    private static bool RemoveCopies(RawAcl list)
    {
        int count = list.Count;
        var allows = new HashSet<GenericAce>();
        for (int index = 0; index < list.Count; index++)
        {
            if (list[index] is not CommonAce { AceQualifier: AceQualifier.AccessAllowed, IsCallback: false } ace)
            {
                continue;
            }

            if (!ace.IsInherited)
            {
                allows.Add(ace);
                continue;
            }

            GenericAce copy = ace.Copy();
            copy.AceFlags &= ~AceFlags.Inherited;
            if (!allows.Add(copy))
            {
                list.RemoveAce(index--);
            }
        }

        return list.Count != count;
    }
}
