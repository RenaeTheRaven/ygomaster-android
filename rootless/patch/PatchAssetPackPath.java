import com.android.tools.smali.dexlib2.DexFileFactory;
import com.android.tools.smali.dexlib2.Opcode;
import com.android.tools.smali.dexlib2.Opcodes;
import com.android.tools.smali.dexlib2.iface.ClassDef;
import com.android.tools.smali.dexlib2.iface.Method;
import com.android.tools.smali.dexlib2.immutable.ImmutableClassDef;
import com.android.tools.smali.dexlib2.immutable.ImmutableDexFile;
import com.android.tools.smali.dexlib2.immutable.ImmutableMethod;
import com.android.tools.smali.dexlib2.immutable.ImmutableMethodImplementation;
import com.android.tools.smali.dexlib2.immutable.instruction.ImmutableInstruction11x;
import com.android.tools.smali.dexlib2.immutable.instruction.ImmutableInstruction21c;
import com.android.tools.smali.dexlib2.immutable.reference.ImmutableStringReference;
import java.io.File;
import java.util.ArrayList;
import java.util.List;

public final class PatchAssetPackPath {
    public static void main(String[] args) throws Exception {
        if (args.length != 3) throw new IllegalArgumentException("INPUT.dex OUTPUT.dex ASSET_PATH");
        var input = DexFileFactory.loadDexFile(new File(args[0]), Opcodes.getDefault());
        List<ClassDef> classes = new ArrayList<>();
        int patched = 0;
        for (ClassDef type : input.getClasses()) {
            if (!type.getType().equals("Lcom/unity3d/player/PlayAssetDeliveryUnityWrapper;")) {
                classes.add(type);
                continue;
            }
            List<Method> methods = new ArrayList<>();
            for (Method method : type.getVirtualMethods()) {
                if (method.getName().equals("getAssetPackPath")
                        && method.getParameterTypes().equals(List.of("Ljava/lang/String;"))
                        && method.getReturnType().equals("Ljava/lang/String;")) {
                    var implementation = new ImmutableMethodImplementation(2, List.of(
                            new ImmutableInstruction21c(Opcode.CONST_STRING, 0,
                                    new ImmutableStringReference(args[2])),
                            new ImmutableInstruction11x(Opcode.RETURN_OBJECT, 0)), List.of(), List.of());
                    methods.add(new ImmutableMethod(method.getDefiningClass(), method.getName(),
                            method.getParameters(), method.getReturnType(), method.getAccessFlags(),
                            method.getAnnotations(), method.getHiddenApiRestrictions(), implementation));
                    patched++;
                } else {
                    methods.add(method);
                }
            }
            classes.add(new ImmutableClassDef(type.getType(), type.getAccessFlags(), type.getSuperclass(),
                    type.getInterfaces(), type.getSourceFile(), type.getAnnotations(), type.getStaticFields(),
                    type.getInstanceFields(), type.getDirectMethods(), methods));
        }
        if (patched != 1) throw new IllegalStateException("Expected one asset pack path method, found " + patched);
        DexFileFactory.writeDexFile(args[1], new ImmutableDexFile(input.getOpcodes(), classes));
    }
}
